using AngleSharp.Html.Parser;
using SmartReader;
using YourFeed.Core;

namespace YourFeed.Channels.Articles;

/// <summary>What can be read from an article's page.</summary>
public sealed record ArticlePage(string? Text, string? Image)
{
    /// <summary>Shorter than this, a page is a teaser or a paywall.</summary>
    private const int MinText = 600;

    public static ArticlePage Read(string html, Uri address)
    {
        var document = new HtmlParser().ParseDocument(html);
        var image = new[] { "meta[property='og:image']", "meta[name='twitter:image']", "meta[property='og:image:url']" }
            .Select(s => document.QuerySelector(s)?.GetAttribute("content"))
            .Select(i => PlainText.WebLink(i, address))
            .FirstOrDefault(i => i is not null);

        var paid = document.QuerySelectorAll("script[type='application/ld+json']")
            .Any(s => s.TextContent.Replace(" ", "").Replace("\"False\"", "false").Replace("\"false\"", "false")
                .Contains("\"isAccessibleForFree\":false", StringComparison.OrdinalIgnoreCase));
        return new ArticlePage(paid ? null : TextOf(html, address), image);
    }

    private static string? TextOf(string html, Uri address)
    {
        using var reader = new Reader(address.AbsoluteUri, html);
        var article = reader.GetArticle();
        if (!article.IsReadable) return null;
        var text = PlainText.FromHtml(article.Content, Core.Article.MaxText);
        return text.Length >= MinText ? text : null;
    }
}
