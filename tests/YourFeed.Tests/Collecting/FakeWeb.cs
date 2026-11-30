using System.Net;
using System.Text;
using YourFeed.Core.Fetching;

namespace YourFeed.Tests.Collecting;

/// <summary>The internet, as far as a test is concerned.</summary>
public sealed class FakeWeb : IWebFetcher
{
    private readonly Dictionary<string, Func<SourceRequest, SourceResponse>> _pages = [];

    public List<SourceRequest> Requests { get; } = [];

    public FakeWeb Serve(string address, string body, string contentType = "application/xml") =>
        Serve(address, request => new SourceResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(body), contentType, new Uri(address)));

    public FakeWeb Serve(string address, Func<SourceRequest, SourceResponse> respond)
    {
        _pages[new Uri(address).AbsoluteUri] = respond;
        return this;
    }

    public FakeWeb Fail(string address, string reason) => Serve(address, _ => throw new FetchException(reason));

    public Task<SourceResponse> FetchAsync(SourceRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        return Task.FromResult(_pages.TryGetValue(request.Address.AbsoluteUri, out var respond)
            ? respond(request)
            : throw new FetchException("The site answered 404 (not found)."));
    }
}
