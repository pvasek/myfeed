using System.Net;

namespace YourFeed.Core.Fetching;

/// <summary>The only way any part of the app makes a request to a source.</summary>
public interface IWebFetcher
{
    /// <exception cref="FetchException">When there is no usable response.</exception>
    Task<SourceResponse> FetchAsync(SourceRequest request, CancellationToken ct = default);
}

public sealed record SourceRequest(Uri Address, string? ETag = null, string? LastModified = null, string? Accept = null);

public sealed record SourceResponse(
    HttpStatusCode Status, byte[] Body, string? ContentType, Uri Address, string? ETag = null, string? LastModified = null,
    Uri? MovedTo = null)
{
    public bool IsUnchanged => Status == HttpStatusCode.NotModified;
}

/// <summary>A request without a usable answer. The message is written for the owner to read.</summary>
public sealed class FetchException(string reason, Exception? inner = null) : Exception(reason, inner)
{
    /// <summary>How long the site asked to be left alone, when it did.</summary>
    public TimeSpan? RetryAfter { get; init; }
}
