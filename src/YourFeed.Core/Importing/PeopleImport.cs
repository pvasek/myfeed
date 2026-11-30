using System.Text;
using System.Text.RegularExpressions;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Core.Importing;

/// <summary>Adds the checked table of X handles: people, their channels, and matches that were rejected. Repeating it changes nothing.</summary>
public sealed partial class PeopleImport(IDocumentStore store)
{
    /// <summary>What the table says, without adding anything.</summary>
    public static IReadOnlyList<(string Handle, Channel Channel)> ChannelsIn(string table) =>
        [.. Rows(table, "x_handle", "bluesky", "mastodon", "x_mirror", "feed", "active_channels").SelectMany(r => ChannelsOf(r).Select(c => (r["x_handle"], c)))];

    public static IReadOnlyList<string> HandlesIn(string table) => [.. Rows(table, "x_handle").Select(r => r["x_handle"]).Where(h => h != "")];

    /// <exception cref="FormatException">When the table isn't the expected one. Nothing has been changed then.</exception>
    public async Task<(int People, int Channels)> ImportAsync(string table, CancellationToken ct = default)
    {
        var rows = Rows(table, "x_handle", "bluesky", "mastodon", "x_mirror", "feed", "active_channels");
        var people = rows.Where(r => r["x_handle"] != "").Select(r => new Person(Person.IdFor(r["x_handle"]), r["x_handle"], r["x_handle"])).DistinctBy(p => p.Id).ToList();
        var channels = rows.SelectMany(ChannelsOf).ToList();

        var addedPeople = 0;
        await store.UpdateAsync<PeopleList>(Documents.People, current =>
        {
            current ??= PeopleList.Empty;
            var missing = people.Where(p => current.People.All(k => k.Id != p.Id)).ToList();
            addedPeople = missing.Count;
            return addedPeople == 0 ? current : new PeopleList([.. current.People, .. missing]);
        }, ct);

        var addedChannels = 0;
        await store.UpdateAsync<ChannelList>(Documents.Channels, current =>
        {
            var all = new OrderedDictionary<string, Channel>((current ?? ChannelList.Empty).Channels.Select(c => KeyValuePair.Create(c.Id, c)));
            addedChannels = 0;
            foreach (var channel in channels)
            {
                // A channel known from before keeps everything, and only learns whose it is.
                if (all.TryAdd(channel.Id, channel)) addedChannels++;
                else if (all[channel.Id].PersonId is null) all[channel.Id] = all[channel.Id] with { PersonId = channel.PersonId };
            }
            return new ChannelList([.. all.Values]);
        }, ct);
        return (addedPeople, addedChannels);
    }

    public async Task<int> ImportRejectedAsync(string table, CancellationToken ct = default)
    {
        var matches = RejectedIn(table);
        await store.UpdateAsync<Rejections>(Documents.Rejections, current => new Rejections([.. (current ?? Rejections.Empty).Matches.Union(matches)]), ct);
        return matches.Count;
    }

    public static IReadOnlyList<Rejections.Match> RejectedIn(string table) => [.. Rows(table, "x_handle", "platform", "where")
        .Where(r => r["platform"] is "bluesky" or "mastodon")
        .Select(r => new Rejections.Match(r["x_handle"], r["platform"] == "bluesky" ? ChannelKind.Bluesky : ChannelKind.Mastodon, r["where"]))];

    private static IEnumerable<Channel> ChannelsOf(Dictionary<string, string> row)
    {
        var active = row["active_channels"].Split(' ');
        var handle = row["x_handle"];
        Channel? New(ChannelKind kind, string? address, string name, string column) =>
            PlainText.WebLink(address) is not { } link ? null : new Channel(Channel.IdFor(kind, link), kind, link, name)
            {
                PersonId = Person.IdFor(handle), IsMirror = column == "mirror",
                State = active.Contains(column) ? ChannelState.Active : ChannelState.Dormant,
            };

        var mastodon = MastodonAccount().Match(row["mastodon"]);
        var feed = Address().Match(row["feed"]).Value;
        return new[]
        {
            New(ChannelKind.Bluesky, BlueskyAddress(row["bluesky"]), handle + " · Bluesky", "bluesky"),
            New(ChannelKind.Mastodon, mastodon.Success ? $"https://{mastodon.Groups[2].Value}/@{mastodon.Groups[1].Value}" : null, handle + " · Mastodon", "mastodon"),
            New(ChannelKind.Bluesky, BlueskyAddress(row["x_mirror"]), handle + " · X mirror", "mirror"),
            New(ChannelKind.Feed, feed, feed == "" ? "" : handle + " · " + (Uri.TryCreate(feed, UriKind.Absolute, out var uri) ? uri.Host : ""), "feed"),
        }.OfType<Channel>();
    }

    private static string? BlueskyAddress(string cell) =>
        BlueskyHandle().Match(cell) is { Success: true } m ? "https://bsky.app/profile/" + m.Groups[1].Value : null;

    private static List<Dictionary<string, string>> Rows(string table, params string[] needed)
    {
        var rows = Cells(table);
        if (rows.Count == 0 || !needed.All(rows[0].Contains)) throw new FormatException("The table doesn't have the expected columns: " + string.Join(", ", needed));
        return [.. rows.Skip(1).Select(r => rows[0].Select((name, i) => (name, i)).ToDictionary(c => c.name, c => c.i < r.Count ? r[c.i].Trim() : ""))];
    }

    /// <summary>Comma-separated values, with quotes.</summary>
    private static List<List<string>> Cells(string table)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        void EndCell() { row.Add(cell.ToString()); cell.Clear(); }
        void EndRow() { EndCell(); if (row.Count > 1 || row[0] != "") rows.Add(row); row = []; }
        for (var i = 0; i < table.Length; i++)
        {
            var c = table[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < table.Length && table[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    [GeneratedRegex(@"^([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)(?: \(|$)")]
    private static partial Regex BlueskyHandle();

    [GeneratedRegex(@"^@([A-Za-z0-9_.-]+)@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)(?: \(|$)")]
    private static partial Regex MastodonAccount();

    [GeneratedRegex(@"^\S+")]
    private static partial Regex Address();
}
