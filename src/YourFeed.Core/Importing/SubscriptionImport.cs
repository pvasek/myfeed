using System.Xml;
using System.Xml.Linq;
using YourFeed.Storage;

namespace YourFeed.Core.Importing;

/// <summary>Adds the feeds of an OPML file as channels. Repeating it adds nothing.</summary>
public sealed class SubscriptionImport(IDocumentStore store)
{
    /// <exception cref="XmlException">When the file is not OPML. Nothing has been changed then.</exception>
    public async Task<(int Added, int Skipped)> ImportAsync(string opml, CancellationToken ct = default)
    {
        using var reader = XmlReader.Create(new StringReader(opml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var found = new OrderedDictionary<string, Channel>();
        var skipped = 0;
        var document = XDocument.Load(reader);
        if (document.Root?.Name != "opml") throw new XmlException("This is not OPML.");
        foreach (var outline in document.Descendants("outline").Where(o => o.Attribute("xmlUrl") is not null))
        {
            var address = PlainText.WebLink((string?)outline.Attribute("xmlUrl"));
            if (address is null)
            {
                skipped++;
                continue;
            }
            var label = outline.Parent?.Name == "outline" ? Text(outline.Parent) : "";
            var id = Channel.IdFor(ChannelKind.Feed, address);
            var channel = found.GetValueOrDefault(id) ?? new Channel(id, ChannelKind.Feed, address, Text(outline) is { Length: > 0 } title ? title : new Uri(address).Host);
            found[id] = label == "" ? channel : channel with { Labels = [.. channel.Labels.Union([label])] };
        }

        var added = 0;
        await store.UpdateAsync<ChannelList>(Documents.Channels, current =>
        {
            current ??= ChannelList.Empty;
            var known = current.Channels.Select(c => c.Id).ToHashSet();
            var channels = found.Values.Where(c => !known.Contains(c.Id)).ToList();
            added = channels.Count;
            return added == 0 ? current : new ChannelList([.. current.Channels, .. channels]);
        }, ct);
        return (added, skipped);
    }

    private static string Text(XElement outline) =>
        PlainText.FromHtml((string?)outline.Attribute("title") ?? (string?)outline.Attribute("text"), 200);
}
