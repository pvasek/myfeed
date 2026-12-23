using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using YourFeed.Channels.Fetching;
using YourFeed.Core.Fetching;

namespace YourFeed.Tests.Fetching;

/// <summary>Against a real local server. Loopback is allowed only where a test says so.</summary>
public sealed class SafeFetcherTests : IAsyncLifetime
{
    private readonly WebApplication _server;
    private readonly string _root;
    private bool _started;

    public SafeFetcherTests()
    {
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _root = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(_root);
        _server = builder.Build();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _server.DisposeAsync();

    /// <summary>Starts the server on first use, after the test has mapped its pages.</summary>
    private SafeFetcher Fetcher(FetchLimits? limits = null)
    {
        if (!_started) ((Microsoft.Extensions.Hosting.IHost)_server).StartAsync().GetAwaiter().GetResult();
        _started = true;
        return new SafeFetcher(limits ?? new FetchLimits(), IPAddress.IsLoopback);
    }

    private Task<SourceResponse> Get(string path, FetchLimits? limits = null) => Fetcher(limits).FetchAsync(new SourceRequest(new Uri(_root + path)));

    private async Task<FetchException> Refused(string path, FetchLimits? limits = null) =>
        await Assert.ThrowsAsync<FetchException>(() => Get(path, limits));

    [Fact]
    public async Task A_page_is_fetched_with_its_type_and_validators()
    {
        _server.MapGet("/feed", (HttpContext c) =>
        {
            c.Response.Headers.ETag = "\"v1\"";
            c.Response.Headers.LastModified = "Fri, 27 Nov 2026 10:00:00 GMT";
            return Results.Text("hello", "application/rss+xml");
        });

        var response = await Get("/feed");

        Assert.Equal("hello", Encoding.UTF8.GetString(response.Body));
        Assert.Equal("application/rss+xml", response.ContentType);
        Assert.Equal(("\"v1\"", "Fri, 27 Nov 2026 10:00:00 GMT"), (response.ETag, response.LastModified));
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://localhost/")]
    [InlineData("http://169.254.169.254/metadata/instance")]
    [InlineData("http://[::1]/")]
    [InlineData("http://2130706433/")]
    [InlineData("http://0x7f.1/")]
    [InlineData("http://[::ffff:10.0.0.1]/")]
    public async Task Internal_addresses_and_names_are_refused_before_connecting(string address)
    {
        var fetcher = new SafeFetcher(new FetchLimits { Total = TimeSpan.FromSeconds(3) }, AddressRules.IsPublic);
        var e = await Assert.ThrowsAsync<FetchException>(() => fetcher.FetchAsync(new SourceRequest(new Uri(address))));
        Assert.Contains("internal address", e.Message);
    }

    [Theory]
    [InlineData("ftp://127.0.0.1/x")]
    [InlineData("file:///etc/passwd")]
    public async Task Only_web_addresses_are_fetched(string address) =>
        await Assert.ThrowsAsync<FetchException>(() => Fetcher().FetchAsync(new SourceRequest(new Uri(address))));

    [Fact]
    public async Task A_redirect_is_followed_and_the_final_address_reported()
    {
        _server.MapGet("/old", () => Results.Redirect("/new"));
        _server.MapGet("/new", () => "moved");

        var response = await Get("/old");

        Assert.Equal("moved", Encoding.UTF8.GetString(response.Body));
        Assert.Equal(_root + "/new", response.Address.ToString());
        Assert.Null(response.MovedTo);
    }

    [Fact]
    public async Task A_token_is_sent_to_its_address_and_not_to_where_that_redirects()
    {
        var seen = new List<string>();
        _server.MapGet("/api", (HttpContext c) => { seen.Add(c.Request.Headers.Authorization.ToString()); return Results.Redirect("/other"); });
        _server.MapGet("/other", (HttpContext c) => { seen.Add(c.Request.Headers.Authorization.ToString()); return "ok"; });

        await Fetcher().FetchAsync(new SourceRequest(new Uri(_root + "/api")) { Token = "secret" });

        Assert.Equal(["Bearer secret", ""], seen);
    }

    [Fact]
    public async Task A_permanent_redirect_is_reported_as_a_move()
    {
        _server.MapGet("/old", () => Results.Redirect("/new", permanent: true));
        _server.MapGet("/new", () => "moved");

        Assert.Equal(_root + "/new", (await Get("/old")).MovedTo?.ToString());
    }

    [Theory]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://169.254.169.254/latest")]
    [InlineData("file:///etc/passwd")]
    public async Task A_redirect_to_somewhere_refused_fails(string target)
    {
        _server.MapGet("/trap", () => Results.Redirect(target));
        await Refused("/trap", new FetchLimits { Total = TimeSpan.FromSeconds(3) });
    }

    [Fact]
    public async Task More_than_five_redirects_fail()
    {
        _server.MapGet("/hop/{n:int}", (int n) => n == 0 ? Results.Text("end") : Results.Redirect($"/hop/{n - 1}"));

        Assert.Equal("end", Encoding.UTF8.GetString((await Get("/hop/5")).Body));
        Assert.Contains("redirects", (await Refused("/hop/6")).Message);
    }

    [Fact]
    public async Task A_body_over_the_limit_fails()
    {
        _server.MapGet("/big", () => new string('x', 2000));
        Assert.Contains("too large", (await Refused("/big", new FetchLimits { MaxBytes = 1000 })).Message);
    }

    [Fact]
    public async Task A_small_body_that_expands_past_the_limit_fails()
    {
        _server.MapGet("/bomb", (HttpContext c) =>
        {
            c.Response.Headers.ContentEncoding = "gzip";
            var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(new byte[5_000_000]);
            return Results.Bytes(packed.ToArray(), "text/plain");
        });
        Assert.Contains("too large", (await Refused("/bomb", new FetchLimits { MaxBytes = 1_000_000 })).Message);
    }

    [Fact]
    public async Task A_compressed_body_is_unpacked()
    {
        _server.MapGet("/packed", (HttpContext c) =>
        {
            c.Response.Headers.ContentEncoding = "gzip";
            var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write("hello"u8);
            return Results.Bytes(packed.ToArray(), "text/plain");
        });
        Assert.Equal("hello", Encoding.UTF8.GetString((await Get("/packed")).Body));
    }

    [Fact]
    public async Task A_response_that_never_ends_is_cut_off()
    {
        _server.MapGet("/slow", async (HttpContext c) =>
        {
            for (var i = 0; i < 100; i++)
            {
                await c.Response.WriteAsync("x", c.RequestAborted);
                await c.Response.Body.FlushAsync(c.RequestAborted);
                await Task.Delay(100, c.RequestAborted);
            }
        });
        Assert.Contains("too long", (await Refused("/slow", new FetchLimits { Total = TimeSpan.FromMilliseconds(500) })).Message);
    }

    [Fact]
    public async Task Stored_validators_are_sent_and_an_unchanged_page_is_reported()
    {
        _server.MapGet("/feed", (HttpContext c) =>
            c.Request.Headers.IfNoneMatch == "\"v1\"" && c.Request.Headers.IfModifiedSince == "Fri, 27 Nov 2026 10:00:00 GMT"
                ? Results.StatusCode(304) : Results.Text("full"));

        var response = await Fetcher().FetchAsync(new SourceRequest(new Uri(_root + "/feed"), "\"v1\"", "Fri, 27 Nov 2026 10:00:00 GMT"));

        Assert.True(response.IsUnchanged);
    }

    [Theory]
    [InlineData("120", 120)]
    [InlineData(null, null)]
    public async Task A_site_that_asks_to_wait_is_reported_with_how_long(string? header, int? seconds)
    {
        _server.MapGet("/busy", (HttpContext c) =>
        {
            if (header is not null) c.Response.Headers.RetryAfter = header;
            return Results.StatusCode(429);
        });
        Assert.Equal(seconds is { } s ? TimeSpan.FromSeconds(s) : null, (await Refused("/busy")).RetryAfter);
    }

    [Theory]
    [InlineData(404, "not found")]
    [InlineData(410, "gone")]
    [InlineData(403, "refused")]
    [InlineData(500, "500")]
    public async Task An_error_answer_is_explained_in_plain_words(int status, string words)
    {
        _server.MapGet("/error", () => Results.StatusCode(status));
        Assert.Contains(words, (await Refused("/error")).Message);
    }

    [Fact]
    public async Task A_site_that_does_not_answer_is_explained_in_plain_words()
    {
        var e = await Assert.ThrowsAsync<FetchException>(() => Fetcher().FetchAsync(new SourceRequest(new Uri("http://127.0.0.1:1/"))));
        Assert.Contains("could not be reached", e.Message);
    }

    [Fact]
    public async Task One_request_at_a_time_per_host_and_a_limit_in_total()
    {
        int now = 0, most = 0;
        _server.MapGet("/count/{n}", async (int n) =>
        {
            var running = Interlocked.Increment(ref now);
            InterlockedMax(ref most, running);
            await Task.Delay(30);
            Interlocked.Decrement(ref now);
            return "ok";
        });
        var fetcher = Fetcher();

        await Task.WhenAll(Enumerable.Range(0, 6).Select(n => fetcher.FetchAsync(new SourceRequest(new Uri($"{_root}/count/{n}")))));

        Assert.Equal(1, most);
    }

    [Fact]
    public async Task Requests_to_different_hosts_run_in_parallel_up_to_the_limit()
    {
        int now = 0, most = 0;
        _server.MapGet("/count", async () =>
        {
            var running = Interlocked.Increment(ref now);
            InterlockedMax(ref most, running);
            await Task.Delay(60);
            Interlocked.Decrement(ref now);
            return "ok";
        });
        var port = new Uri(_root).Port;
        var fetcher = Fetcher(new FetchLimits { Parallel = 3 });
        string[] hosts = ["127.0.0.1", "localhost", "a.localhost", "b.localhost", "c.localhost", "d.localhost"];

        await Task.WhenAll(hosts.Select(async h =>
        {
            try { await fetcher.FetchAsync(new SourceRequest(new Uri($"http://{h}:{port}/count"))); }
            catch (FetchException) { }
        }));

        Assert.InRange(most, 2, 3);
    }

    [Fact]
    public async Task Requests_carry_a_generic_name_and_no_cookies()
    {
        var seen = new List<string>();
        _server.MapGet("/who", (HttpContext c) =>
        {
            seen.Add(c.Request.Headers.UserAgent + "|" + c.Request.Headers.Cookie + "|" + c.Request.Headers.Referer);
            c.Response.Headers.SetCookie = "id=1";
            return "ok";
        });
        var fetcher = Fetcher();
        await fetcher.FetchAsync(new SourceRequest(new Uri(_root + "/who")));
        await fetcher.FetchAsync(new SourceRequest(new Uri(_root + "/who")));

        Assert.All(seen, s => Assert.Equal("Mozilla/5.0 (compatible; FeedReader/1.0)||", s));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }
}
