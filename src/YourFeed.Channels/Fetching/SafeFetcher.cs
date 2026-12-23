using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels.Fetching;

public sealed record FetchLimits
{
    public int MaxBytes { get; init; } = 5 * 1024 * 1024;
    public int MaxRedirects { get; init; } = 5;
    public TimeSpan Connect { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan Total { get; init; } = TimeSpan.FromSeconds(30);
    public int Parallel { get; init; } = 8;
}

/// <summary>Fetches from sources, which are not trusted: limits on everything, and no internal addresses.</summary>
public sealed class SafeFetcher : IWebFetcher, IDisposable
{
    private readonly FetchLimits _limits;
    private readonly Func<IPAddress, bool> _isAllowed;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _all;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _hosts = new(StringComparer.OrdinalIgnoreCase);

    public SafeFetcher() : this(new FetchLimits(), AddressRules.IsPublic) { }

    public SafeFetcher(FetchLimits limits, Func<IPAddress, bool> isAllowed)
    {
        (_limits, _isAllowed) = (limits, isAllowed);
        _all = new SemaphoreSlim(limits.Parallel);
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            UseProxy = false,
            ConnectTimeout = limits.Connect,
            ConnectCallback = ConnectAsync,
        })
        {
            Timeout = Timeout.InfiniteTimeSpan, // each request has its own
        };
    }

    public async Task<SourceResponse> FetchAsync(SourceRequest request, CancellationToken ct = default)
    {
        var address = request.Address;
        Uri? movedTo = null;
        var movedOnly = true;
        for (var redirects = 0; ; redirects++)
        {
            if (redirects > _limits.MaxRedirects) throw new FetchException($"The site sent more than {_limits.MaxRedirects} redirects.");
            if (address.Scheme is not ("http" or "https")) throw new FetchException("The address is not a web address.");

            var (response, next, permanent) = await OnceAsync(request with { Address = address, Token = redirects == 0 ? request.Token : null }, ct);
            if (next is null) return response! with { MovedTo = movedTo };

            address = next;
            movedOnly &= permanent;
            if (movedOnly) movedTo = next;
        }
    }

    private async Task<(SourceResponse? Response, Uri? Redirect, bool Permanent)> OnceAsync(SourceRequest request, CancellationToken ct)
    {
        var host = _hosts.GetOrAdd(request.Address.Authority, _ => new SemaphoreSlim(1));
        // The host first, so requests that wait for a busy host don't hold up the others.
        await host.WaitAsync(ct);
        try
        {
            await _all.WaitAsync(ct);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(_limits.Total);
                try
                {
                    return await SendAsync(request, timeout.Token);
                }
                catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
                {
                    throw new FetchException("The site took too long to answer.", e);
                }
                catch (HttpRequestException e)
                {
                    throw e.InnerException as FetchException ?? new FetchException("The site could not be reached.", e);
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    throw new FetchException("The site broke off its answer.", e);
                }
            }
            finally { _all.Release(); }
        }
        finally { host.Release(); }
    }

    private async Task<(SourceResponse?, Uri?, bool)> SendAsync(SourceRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, request.Address);
        message.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; FeedReader/1.0)");
        message.Headers.TryAddWithoutValidation("Accept", request.Accept ?? "*/*");
        if (request.Token is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Token);
        if (request.ETag is not null) message.Headers.TryAddWithoutValidation("If-None-Match", request.ETag);
        if (request.LastModified is not null) message.Headers.TryAddWithoutValidation("If-Modified-Since", request.LastModified);

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        var status = (int)response.StatusCode;

        if (status is 301 or 302 or 303 or 307 or 308)
        {
            var next = response.Headers.Location is { } location ? new Uri(request.Address, location) : null;
            return (null, next ?? throw new FetchException("The site sent a redirect without an address."), status is 301 or 308);
        }
        if (status == 304) return (New([]), null, false);
        if (!response.IsSuccessStatusCode) throw new FetchException(Explain(status)) { Status = status, RetryAfter = WaitOf(response.Headers.RetryAfter) };
        return (New(await ReadAsync(response.Content, ct)), null, false);

        SourceResponse New(byte[] body) => new(response.StatusCode, body, First(response.Content.Headers, "Content-Type"), request.Address,
            First(response.Headers, "ETag"), First(response.Content.Headers, "Last-Modified"));
    }

    private async Task<byte[]> ReadAsync(HttpContent content, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (body.Length + read > _limits.MaxBytes) throw new FetchException("The answer is too large.");
            body.Write(buffer, 0, read);
        }
        return body.ToArray();
    }

    /// <summary>Connects only to a checked address. The name isn't resolved again, so its answer can't change in between.</summary>
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        IPAddress[] addresses;
        try { addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct); }
        catch (SocketException e) { throw new FetchException("The site's name does not exist.", e); }

        // One internal address among several is enough to refuse the name.
        if (addresses.Length == 0 || !addresses.All(_isAllowed)) throw new FetchException("The address leads to an internal address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static string? First(HttpHeaders headers, string name) => headers.TryGetValues(name, out var values) ? values.First() : null;

    private static TimeSpan? WaitOf(RetryConditionHeaderValue? header)
    {
        var wait = header?.Delta ?? (header?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return wait > TimeSpan.Zero ? wait : null;
    }

    private static string Explain(int status) => status switch
    {
        401 or 403 => $"The site refused the request ({status}).",
        404 => "The page was not found (404).",
        410 => "The page is gone (410).",
        429 => "The site asked for fewer requests (429).",
        _ => $"The site answered with an error ({status}).",
    };

    public void Dispose() => _http.Dispose();
}
