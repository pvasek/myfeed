using System.Security.Cryptography;
using System.Text;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Channels.Articles;

/// <summary>Gets the text and picture of every kept item, once.</summary>
public sealed class ArticleStage(IDocumentStore store, IWebFetcher web, TimeProvider clock)
{
    private const int DaysBack = 3;
    private const int Parallel = 6;

    public async Task RunAsync(CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var from = today.AddDays(-DaysBack);
        var leftOut = (await new VerdictLog(store).ReadAsync(from, today, ct)).Where(v => !v.Keep).Select(v => v.Id).ToHashSet();
        var done = (await store.ListAsync(Documents.ArticlesFolder, ct)).ToHashSet();
        var waiting = (await new ItemLog(store).ReadAsync(from, today, ct))
            .Where(i => !leftOut.Contains(i.Id) && !done.Contains(Documents.Article(i.Id)));

        await System.Threading.Tasks.Parallel.ForEachAsync(waiting, new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct },
            async (item, token) => await store.TryCreateAsync(Documents.Article(item.Id), await GetAsync(item, token), token));
    }

    private async Task<Article> GetAsync(Item item, CancellationToken ct)
    {
        var text = (await store.ReadAsync<FeedText>(Documents.FeedText(item.Id), ct))?.Value.Text;
        // A post is whole by itself, but what it points to is worth reading too.
        var pointsElsewhere = item.IsPost && item.Link is not null && item.Link != item.PostLink;
        var page = (text is null || pointsElsewhere) && item.Link is not null ? await PageAsync(new Uri(item.Link), ct) : null;
        text = pointsElsewhere && text is not null && page?.Text is not null ? PlainText.Shorten(text + "\n\n" + page.Text, Article.MaxText) : text ?? page?.Text;

        var image = await PictureAsync(item.Image ?? page?.Image, ct);
        return text is null ? new Article(TextKind.Excerpt, item.Excerpt, image) : new Article(TextKind.Full, text, image);
    }

    private async Task<ArticlePage?> PageAsync(Uri address, CancellationToken ct)
    {
        try
        {
            var response = await web.FetchAsync(new SourceRequest(address, Accept: "text/html"), ct);
            if (response.ContentType?.Contains("html", StringComparison.OrdinalIgnoreCase) != true) return null;
            return ArticlePage.Read(Encoding.UTF8.GetString(response.Body), response.Address);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Whatever is wrong with a page, the item still has its excerpt.
            return null;
        }
    }

    private async Task<string?> PictureAsync(string? address, CancellationToken ct)
    {
        if (address is null) return null;
        byte[]? jpeg;
        try
        {
            jpeg = Picture.ToJpeg((await web.FetchAsync(new SourceRequest(new Uri(address), Accept: "image/*"), ct)).Body);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
        if (jpeg is null) return null;

        var hash = Convert.ToHexStringLower(SHA256.HashData(jpeg))[..32];
        await store.TryCreateBytesAsync(Documents.Image(hash), jpeg, ct);
        return hash;
    }
}
