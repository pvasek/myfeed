using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels;

public sealed record Feed(string Title, IReadOnlyList<Entry> Entries);

/// <summary>Reads the entries of a feed document: RSS 2.0, RSS 1.0 (RDF), Atom and JSON Feed.</summary>
public static partial class FeedParser
{
    private const int MaxEntries = 1000;
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Rss1 = "http://purl.org/rss/1.0/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace DublinCore = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";

    private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";

    static FeedParser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static IReadOnlyList<Entry> Parse(byte[] content, Uri address) => Read(content, address).Entries;

    public static Feed? TryRead(byte[] content, Uri address)
    {
        try { return Read(content, address); }
        catch (FetchException) { return null; }
    }

    private static Feed Read(byte[] content, Uri address)
    {
        var text = Decode(content).TrimStart('﻿', ' ', '\t', '\r', '\n');
        try
        {
            var (title, entries) = text.StartsWith('{') ? FromJson(text, address) : FromXml(text, address);
            return new Feed(PlainText.FromHtml(title, 200), [.. entries.Take(MaxEntries).OfType<Entry>()]);
        }
        catch (Exception e) when (e is XmlException or JsonException or NotAFeedException or InvalidOperationException)
        {
            throw new FetchException("The answer is not a feed.", e);
        }
    }

    private static (string? Title, IEnumerable<Entry?> Entries) FromXml(string text, Uri address)
    {
        using var reader = XmlReader.Create(new StringReader(Repair(text)), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CheckCharacters = false,
        });
        var root = XDocument.Load(reader).Root!;

        if (root.Name == Atom + "feed") return ((string?)root.Element(Atom + "title"), [.. root.Elements(Atom + "entry").Take(MaxEntries).Select(e => FromAtom(e, address))]);
        if (root.Name.LocalName is "rss" or "RDF")
            return ((string?)root.Elements().FirstOrDefault(e => e.Name.LocalName == "channel")?.Elements().FirstOrDefault(e => e.Name.LocalName == "title"),
                [.. root.Descendants().Where(e => e.Name.LocalName == "item" && (e.Name.Namespace == XNamespace.None || e.Name.Namespace == Rss1)).Take(MaxEntries).Select(e => FromRss(e, address))]);
        throw new NotAFeedException();
    }

    private static Entry? FromRss(XElement item, Uri address)
    {
        string? Of(string name) => (string?)item.Element(item.Name.Namespace + name);
        var guid = item.Element("guid");
        var link = Of("link");
        if (string.IsNullOrWhiteSpace(link) && (string?)guid?.Attribute("isPermaLink") != "false") link = (string?)guid;
        return New(
            (string?)guid ?? (string?)item.Attribute(Rdf + "about"), Of("title"), PlainText.WebLink(link, guid is not null && link == (string?)guid ? null : address),
            Of("description") ?? (string?)item.Element(Content + "encoded"),
            Of("pubDate") ?? (string?)item.Element(DublinCore + "date"),
            (string?)item.Element(Content + "encoded"), ImageOf(item), address);
    }

    private static Entry? FromAtom(XElement entry, Uri address)
    {
        var link = entry.Elements(Atom + "link").FirstOrDefault(l => (string?)l.Attribute("rel") is null or "alternate");
        var relativeTo = (link ?? entry).AncestorsAndSelf().Select(a => (string?)a.Attribute(XNamespace.Xml + "base")).FirstOrDefault(b => b is not null);
        return New(
            (string?)entry.Element(Atom + "id"), (string?)entry.Element(Atom + "title"),
            PlainText.WebLink((string?)link?.Attribute("href"), Uri.TryCreate(address, relativeTo ?? "", out var b) ? b : address),
            (string?)(entry.Element(Atom + "summary") ?? entry.Element(Atom + "content")),
            (string?)(entry.Element(Atom + "published") ?? entry.Element(Atom + "updated")),
            (string?)entry.Element(Atom + "content"), ImageOf(entry), address);
    }

    private static (string? Title, IEnumerable<Entry?> Entries) FromJson(string text, Uri address)
    {
        using var document = JsonDocument.Parse(text);
        if (!document.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) throw new NotAFeedException();
        var title = document.RootElement.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return (title, [.. items.EnumerateArray().Take(MaxEntries).Select(item =>
        {
            string? Of(string name) => item.TryGetProperty(name, out var v) && v.ValueKind is (JsonValueKind.String or JsonValueKind.Number)
                ? v.ToString() : null;
            return New(Of("id"), Of("title"), PlainText.WebLink(Of("url") ?? Of("external_url"), address),
                Of("summary") ?? Of("content_html") ?? (Of("content_text") is { } plain ? WebUtility.HtmlEncode(plain) : null),
                Of("date_published") ?? Of("date_modified"),
                Of("content_html") ?? (Of("content_text") is { } text2 ? WebUtility.HtmlEncode(text2) : null), Of("image") ?? Of("banner_image"), address);
        })]);
    }

    private static string? ImageOf(XElement entry) =>
        (string?)(entry.Descendants(Media + "thumbnail").FirstOrDefault()
            ?? entry.Descendants(Media + "content").FirstOrDefault(IsImage)
            ?? entry.Elements("enclosure").FirstOrDefault(IsImage))?.Attribute("url");

    private static bool IsImage(XElement e) =>
        (string?)e.Attribute("medium") == "image" || ((string?)e.Attribute("type"))?.StartsWith("image/", StringComparison.Ordinal) == true;

    /// <summary>Shorter than this, what a feed calls content is usually only a teaser.</summary>
    private const int FullTextFrom = 1500;

    private static Entry? New(string? id, string? title, string? link, string? excerpt, string? date, string? content, string? image, Uri address)
    {
        var shownExcerpt = PlainText.FromHtml(excerpt, 600);
        var shownTitle = PlainText.FromHtml(title, 300);
        if (shownTitle == "") shownTitle = PlainText.Shorten(shownExcerpt, 100);
        if (shownTitle == "") return null;

        var sourceId = new[] { id?.Trim(), link }.FirstOrDefault(i => !string.IsNullOrEmpty(i)) ?? Hash.Of(shownTitle);
        if (sourceId.Length > 300) sourceId = Hash.Of(sourceId);
        var text = PlainText.FromHtml(content, Article.MaxText);
        return new Entry(sourceId, shownTitle, link, shownExcerpt, FeedDate.Parse(date))
        {
            Image = PlainText.WebLink(image, address),
            Html = content ?? excerpt,
            FullText = text.Length >= FullTextFrom ? text : null,
        };
    }

    private static string Decode(byte[] content)
    {
        var start = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 200));
        var encoding = Encoding.UTF8;
        if (Declaration().Match(start) is { Success: true } declared)
        {
            try { encoding = Encoding.GetEncoding(declared.Groups[1].Value); }
            catch (ArgumentException) { }
        }
        using var reader = new StreamReader(new MemoryStream(content), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Fixes what would make an otherwise good document unreadable: control characters and HTML's named characters.</summary>
    private static string Repair(string xml) =>
        NamedCharacter().Replace(ControlCharacter().Replace(xml, ""), m =>
        {
            var decoded = WebUtility.HtmlDecode(m.Value);
            return decoded == m.Value ? m.Value : string.Concat(decoded.EnumerateRunes().Select(r => $"&#{r.Value};"));
        });

    [GeneratedRegex("""^\s*<\?xml[^>]*encoding=["']([A-Za-z0-9_-]+)["']""")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F]|&#(x0*([0-8BbCcEeFf]|1[0-9A-Fa-f])|0*([0-8]|1[124-9]|2\d|3[01]));")]
    private static partial Regex ControlCharacter();

    [GeneratedRegex("&(?!(amp|lt|gt|quot|apos);)[A-Za-z][A-Za-z0-9]{1,31};")]
    private static partial Regex NamedCharacter();

    private sealed class NotAFeedException : Exception;
}
