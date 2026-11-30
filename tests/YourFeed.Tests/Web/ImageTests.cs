using System.Net;
using YourFeed.Core;

namespace YourFeed.Tests.Web;

public sealed class ImageTests : IDisposable
{
    private const string Hash = "0123456789abcdef0123456789abcdef";
    private readonly WebApp _app = new();

    [Fact]
    public async Task A_stored_image_is_served_from_storage_and_may_be_kept_by_the_browser()
    {
        await _app.Store.TryCreateBytesAsync(Documents.Image(Hash), [0xFF, 0xD8, 1]);

        var response = await _app.CreateClient().GetAsync($"/images/{Hash}.jpg");

        Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal([0xFF, 0xD8, 1], await response.Content.ReadAsByteArrayAsync());
        Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
        Assert.True(response.Headers.CacheControl.Private);
    }

    [Theory]
    [InlineData("/images/ffffffffffffffffffffffffffffffff.jpg")]
    [InlineData("/images/..%2Fuser%2Fsettings.json")]
    [InlineData("/images/notahash.jpg")]
    public async Task Anything_else_is_not_found(string path) =>
        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().GetAsync(path)).StatusCode);

    public void Dispose() => _app.Dispose();
}
