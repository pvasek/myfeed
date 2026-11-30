using System.Net;
using System.Text;
using SkiaSharp;
using YourFeed.Channels.Articles;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Fetching;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;

namespace YourFeed.Tests.Articles;

public sealed class ArticleTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private const string Page = "https://example.com/post";

    private static string Saved(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saved", "pages", name));

    private static string LongText => string.Concat(Enumerable.Repeat("<p>This paragraph has enough words in it to look like a real article to a reader. </p>", 30));

    private async Task<Item> Collected(string? link = Page, string? image = null, string id = "a")
    {
        var item = new Item(id, "c", "Title", link, "The excerpt.", _world.Clock.GetUtcNow(), _world.Clock.GetUtcNow()) { Image = image };
        await new ItemLog(_world.Store).AppendAsync([item], _world.Clock.GetUtcNow());
        return item;
    }

    private void ServePage(string html, string address = Page) => _world.Web.Serve(address, html, "text/html; charset=utf-8");

    private void ServeImage(string address, byte[] bytes) =>
        _world.Web.Serve(address, r => new SourceResponse(HttpStatusCode.OK, bytes, "image/png", r.Address));

    private async Task<Article> Read(string id = "a")
    {
        await new ArticleStage(_world.Store, _world.Web, _world.Clock).RunAsync();
        return (await _world.Store.ReadAsync<Article>(Documents.Article(id)))!.Value;
    }

    private static byte[] Png(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var data = bitmap.Encode(format, 80);
        return data.ToArray();
    }

    [Theory]
    [InlineData("blog.html", "free-threaded")]
    [InlineData("article.html", "SHALL NOT")]
    public async Task The_text_of_a_saved_real_article_is_extracted(string page, string contains)
    {
        await Collected();
        ServePage(Saved(page));

        var article = await Read();

        Assert.Equal(TextKind.Full, article.Kind);
        Assert.Contains(contains, article.Text);
        Assert.DoesNotContain("<", article.Text);
    }

    [Theory]
    [InlineData("<html><body><nav>Home</nav><p>Subscribe to continue reading.</p></body></html>")]
    [InlineData("<html><body></body></html>")]
    [InlineData("")]
    public async Task A_page_without_an_article_falls_back_to_the_excerpt(string html)
    {
        await Collected();
        ServePage(html);

        Assert.Equal((TextKind.Excerpt, "The excerpt."), ((await Read()).Kind, (await Read()).Text));
    }

    [Fact]
    public async Task A_readable_teaser_is_not_the_article()
    {
        await Collected();
        var teaser = "<p>" + string.Concat(Enumerable.Repeat("The first words of a story, with commas, to tempt the reader. ", 9)) + "</p>";
        ServePage($"<html><body><article>{teaser}</article></body></html>");
        Assert.True(new SmartReader.Reader(Page, $"<html><body><article>{teaser}</article></body></html>").GetArticle().IsReadable);

        Assert.Equal((TextKind.Excerpt, "The excerpt."), ((await Read()).Kind, (await Read()).Text));
    }

    [Fact]
    public void A_picture_that_claims_a_huge_size_is_refused_before_it_is_decoded()
    {
        using var codec = SKCodec.Create(new MemoryStream(HugeHeader()));
        Assert.Equal((60_000, 60_000), (codec!.Info.Width, codec.Info.Height));

        Assert.Null(Picture.ToJpeg(HugeHeader()));
    }

    [Fact]
    public async Task A_front_page_is_not_an_article()
    {
        await Collected();
        ServePage(Saved("front.html"));
        Assert.Equal(TextKind.Excerpt, (await Read()).Kind);
    }

    [Fact]
    public async Task A_page_that_says_it_is_not_free_falls_back_to_the_excerpt()
    {
        await Collected();
        ServePage($$"""<html><head><script type="application/ld+json">{"@type":"NewsArticle","isAccessibleForFree":false}</script></head><body><article>{{LongText}}</article></body></html>""");
        Assert.Equal(TextKind.Excerpt, (await Read()).Kind);
    }

    [Fact]
    public async Task A_refusal_falls_back_to_the_excerpt()
    {
        await Collected();
        _world.Web.Fail(Page, "The site refused the request (403).");
        Assert.Equal((TextKind.Excerpt, "The excerpt."), ((await Read()).Kind, (await Read()).Text));
    }

    [Fact]
    public async Task A_page_that_is_not_html_falls_back_to_the_excerpt()
    {
        await Collected();
        _world.Web.Serve(Page, $"<html><body><article>{LongText}</article></body></html>", "application/pdf");
        Assert.Equal(TextKind.Excerpt, (await Read()).Kind);
    }

    [Fact]
    public async Task An_item_without_a_link_uses_its_excerpt_and_fetches_nothing()
    {
        await Collected(link: null);
        Assert.Equal(TextKind.Excerpt, (await Read()).Kind);
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task Nothing_is_fetched_when_the_feed_carries_the_full_text()
    {
        const string feed = "https://example.com/feed.xml";
        await _world.Follow(feed);
        _world.Web.Serve(feed, $"""<rss xmlns:content="http://purl.org/rss/1.0/modules/content/"><channel><item><guid>1</guid><title>T</title><link>{Page}</link><pubDate>Fri, 27 Nov 2026 10:00:00 GMT</pubDate><description>Short</description><content:encoded><![CDATA[{LongText}]]></content:encoded></item></channel></rss>""");
        await _world.Collect();
        var item = Assert.Single(await _world.Items());

        var article = await Read(item.Id);

        Assert.Equal(TextKind.Full, article.Kind);
        Assert.StartsWith("This paragraph has enough words", article.Text);
        Assert.Equal([feed], _world.Web.Requests.Select(r => r.Address.ToString()));
    }

    [Fact]
    public async Task A_post_that_points_to_a_page_brings_its_own_words_and_the_pages_text()
    {
        await new ItemLog(_world.Store).AppendAsync([new Item("a", "c", "T", Page, "My words.", _world.Clock.GetUtcNow(), _world.Clock.GetUtcNow()) { IsPost = true, PostLink = "https://net.example/1" }], _world.Clock.GetUtcNow());
        await _world.Store.TryCreateAsync(Documents.FeedText("a"), new FeedText("My words."));
        ServePage($"<html><body><article>{LongText}</article></body></html>");
        var article = await Read();
        Assert.StartsWith("My words.", article.Text);
        Assert.Contains("This paragraph has enough words", article.Text);
    }

    [Fact]
    public async Task A_post_by_itself_is_its_own_text_and_nothing_is_fetched()
    {
        await new ItemLog(_world.Store).AppendAsync([new Item("a", "c", "T", "https://net.example/1", "My words.", _world.Clock.GetUtcNow(), _world.Clock.GetUtcNow()) { IsPost = true, PostLink = "https://net.example/1" }], _world.Clock.GetUtcNow());
        await _world.Store.TryCreateAsync(Documents.FeedText("a"), new FeedText("My words."));
        Assert.Equal((TextKind.Full, "My words."), ((await Read()).Kind, (await Read()).Text));
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task Left_out_items_are_not_fetched()
    {
        await Collected();
        await new VerdictLog(_world.Store).AppendAsync([new Verdict("a", false, "no", [], ItemKind.Article, false)], DateOnly.FromDateTime(_world.Clock.GetUtcNow().UtcDateTime));
        await new ArticleStage(_world.Store, _world.Web, _world.Clock).RunAsync();
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task An_article_is_fetched_once()
    {
        await Collected();
        ServePage(Saved("blog.html"));
        await Read();
        await Read();
        Assert.Single(_world.Web.Requests, r => r.Address.ToString() == Page);
    }

    [Fact]
    public async Task Text_is_limited_in_length()
    {
        await Collected();
        ServePage("<html><body><article>" + string.Concat(Enumerable.Repeat(LongText, 100)) + "</article></body></html>");
        Assert.InRange((await Read()).Text.Length, 1000, 60_000);
    }

    [Fact]
    public async Task The_preview_image_of_the_page_is_re_encoded_to_a_bounded_size_and_stored()
    {
        await Collected();
        ServePage($"""<html><head><meta property="og:image" content="/big.png"></head><body><article>{LongText}</article></body></html>""");
        ServeImage("https://example.com/big.png", Png(3000, 1500));

        var article = await Read();

        var bytes = await _world.Store.ReadBytesAsync(Documents.Image(article.Image!));
        using var stored = SKBitmap.Decode(bytes);
        Assert.Equal((800, 400), (stored.Width, stored.Height));
        Assert.Equal([0xFF, 0xD8], bytes![..2]);
    }

    [Fact]
    public async Task The_image_of_the_feed_entry_comes_first()
    {
        await Collected(image: "https://example.com/entry.png");
        ServePage($"""<html><head><meta property="og:image" content="/page.png"></head><body><article>{LongText}</article></body></html>""");
        ServeImage("https://example.com/entry.png", Png(400, 300));

        Assert.NotNull((await Read()).Image);
        Assert.DoesNotContain(_world.Web.Requests, r => r.Address.AbsolutePath == "/page.png");
    }

    [Fact]
    public async Task A_small_image_is_not_enlarged()
    {
        await Collected(image: "https://example.com/i.png");
        ServePage("");
        ServeImage("https://example.com/i.png", Png(400, 300));
        using var stored = SKBitmap.Decode(await _world.Store.ReadBytesAsync(Documents.Image((await Read()).Image!)));
        Assert.Equal(400, stored.Width);
    }

    public static TheoryData<string> BadImages => ["svg", "html", "truncated", "empty", "tiny", "huge", "missing"];

    [Theory, MemberData(nameof(BadImages))]
    public async Task Anything_that_is_not_a_usable_picture_is_refused(string kind)
    {
        await Collected(image: "https://example.com/i.png");
        ServePage($"<html><body><article>{LongText}</article></body></html>");
        if (kind != "missing")
            ServeImage("https://example.com/i.png", kind switch
            {
                "svg" => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"),
                "html" => Encoding.UTF8.GetBytes("<html></html>"),
                "truncated" => Png(500, 500)[..60],
                "empty" => [],
                "tiny" => Png(8, 8),
                _ => HugeHeader(),
            });

        var article = await Read();

        Assert.Null(article.Image);
        Assert.Equal(TextKind.Full, article.Kind);
    }

    /// <summary>A small file that claims to be 60,000 by 60,000 pixels.</summary>
    private static byte[] HugeHeader()
    {
        var png = Png(10, 10);
        new byte[] { 0, 0, 0xEA, 0x60, 0, 0, 0xEA, 0x60 }.CopyTo(png, 16);
        // The header's checksum, so nothing but the size is wrong with it.
        var crc = 0xFFFFFFFFu;
        foreach (var b in png[12..29])
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), ~crc);
        return png;
    }

    [Fact]
    public async Task A_crash_between_image_and_article_is_made_good_by_the_next_run()
    {
        await Collected(image: "https://example.com/i.png");
        ServePage($"<html><body><article>{LongText}</article></body></html>");
        ServeImage("https://example.com/i.png", Png(400, 300));
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = "articles/" };
        await Assert.ThrowsAsync<CrashException>(() => new ArticleStage(_world.Store, _world.Web, _world.Clock).RunAsync());
        _world.Store = real;

        Assert.NotNull((await Read()).Image);
    }

    public void Dispose() => _world.Dispose();
}
