using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace YourFeed.Core;

/// <summary>Turns whatever a source sends into text that is safe to show as text.</summary>
public static partial class PlainText
{
    public static string FromHtml(string? html, int maxLength = 100_000)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var document = new HtmlParser().ParseDocument(html);
        foreach (var hidden in document.QuerySelectorAll("script, style, template, noscript").ToList()) hidden.Remove();
        foreach (var block in document.QuerySelectorAll("p, br, li, div, h1, h2, h3, h4, tr, blockquote")) block.After(document.CreateTextNode(" "));
        return Shorten(Spaces().Replace(document.Body?.TextContent ?? "", " ").Trim(), maxLength);
    }

    /// <summary>Text that already is text, such as a model's, on one line and of bounded length.</summary>
    public static string Clean(string? text, int maxLength) => Shorten(Spaces().Replace(text ?? "", " ").Trim(), maxLength);

    public static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength) return text;
        var cut = text.LastIndexOf(' ', maxLength - 1);
        var end = cut > maxLength / 2 ? cut : maxLength - 1;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end].TrimEnd(' ', ',', ';', ':', '.') + "…";
    }

    /// <summary>The text up to the end of its sentence number <paramref name="most"/>.</summary>
    public static string FirstSentences(string text, int most) => string.Join(' ', SentenceEnd().Split(text).Take(most));

    /// <summary>An absolute HTTP or HTTPS address, or nothing.</summary>
    public static string? WebLink(string? link, Uri? relativeTo = null)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        var found = Uri.TryCreate(link.Trim(), UriKind.Absolute, out var absolute) && absolute.Scheme != "file"
            || relativeTo is not null && Uri.TryCreate(relativeTo, link.Trim(), out absolute);
        return found && absolute!.Scheme is ("http" or "https") && absolute!.UserInfo == "" ? absolute.AbsoluteUri : null;
    }

    [GeneratedRegex(@"[\s ​\p{Cc}]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(?<=[.!?][""”’)]?)\s+(?=[""“‘(]?\p{Lu})")]
    private static partial Regex SentenceEnd();
}
