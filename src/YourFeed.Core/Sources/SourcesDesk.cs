using YourFeed.Storage;

namespace YourFeed.Core.Sources;

public sealed record NewChannel(ChannelKind Kind, string Address, string Title)
{
    public string? PersonId { get; init; }
    public bool IsMirror { get; init; }
    public ChannelState State { get; init; } = ChannelState.Active;
}

public sealed record SourcesPage(IReadOnlyList<PersonView> People, IReadOnlyList<ChannelView> Others)
{
    public int Covered => People.Count(p => p.IsCovered);
    public int NotCovered => People.Count - Covered;
}

/// <param name="IsCovered">At least one channel of the person is read.</param>
public sealed record PersonView(Person Person, IReadOnlyList<ChannelView> Channels, bool IsCovered);

public sealed record ChannelView(Channel Channel, ChannelHealth Health);

/// <summary>What the reader follows, and changes to it.</summary>
public sealed class SourcesDesk(IDocumentStore store, TimeProvider clock)
{
    /// <summary>Read, and with a post in the last 30 days as far as is known.</summary>
    private bool IsActive(ChannelView c) =>
        Coverage.IsActive(c.Channel, c.Health, Now);

    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<SourcesPage> PageAsync(CancellationToken ct = default)
    {
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var people = ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People;
        var channels = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
            .Where(c => c.State != ChannelState.Removed)
            .Select(c => new ChannelView(c, health.Of(c.Id))).ToList();

        var onX = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).X.Handles.Select(Person.IdFor).ToHashSet();
        channels.AddRange(people.Where(p => onX.Contains(p.Id)).Select(p => XChannel.For(p)).OfType<Channel>().Select(c => new ChannelView(c, health.Of(c.Id))));
        var byPerson = channels.Where(c => c.Channel.PersonId is not null).ToLookup(c => c.Channel.PersonId);
        return new SourcesPage(
            [.. people.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(p => new PersonView(p, [.. byPerson[p.Id]], byPerson[p.Id].Any(IsActive)))],
            [.. channels.Where(c => c.Channel.PersonId is null).OrderBy(c => c.Channel.Title, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>False when it is already followed, or isn't an address.</summary>
    public async Task<bool> AddAsync(NewChannel added, CancellationToken ct = default)
    {
        if (PlainText.WebLink(added.Address) is not { } address) return false;
        var id = Channel.IdFor(added.Kind, address);
        var title = PlainText.Clean(added.Title, 200);
        var isNew = false;
        await ChangeAsync(channels =>
        {
            var known = new ChannelList(channels).Find(added.Kind, address);
            isNew = known is null || known.State != added.State;
            if (known is null)
                return [.. channels, new Channel(id, added.Kind, address, title == "" ? new Uri(address).Host : title) { PersonId = added.PersonId, IsMirror = added.IsMirror, State = added.State }];
            return isNew ? [.. channels.Select(c => c.Id == known.Id ? c with { State = added.State, PersonId = added.PersonId ?? c.PersonId } : c)] : channels;
        }, ct);
        return isNew;
    }

    public Task<bool> RemoveAsync(string id, CancellationToken ct = default) => ChangeOneAsync(id, c => c with { State = ChannelState.Removed }, ct);

    public async Task<bool> RenameAsync(string id, string title, CancellationToken ct = default)
    {
        var clean = PlainText.Clean(title, 200);
        return clean != "" && await ChangeOneAsync(id, c => c with { Title = clean }, ct);
    }

    public Task<bool> SetDigestAsync(string id, bool isDigest, CancellationToken ct = default) => ChangeOneAsync(id, c => c with { IsDigest = isDigest }, ct);

    /// <summary>The channel has moved. It keeps everything else, and is tried at once.</summary>
    public async Task<bool> ReplaceAddressAsync(string id, string address, CancellationToken ct = default)
    {
        if (PlainText.WebLink(address) is not { } link || !await ChangeOneAsync(id, c => c with { Address = link }, ct)) return false;
        await store.UpdateAsync<HealthList>(Documents.Health, h => new HealthList((h ?? HealthList.Empty).Channels
            .ToDictionary(p => p.Key, p => p.Key == id ? new ChannelHealth { NewestEntry = p.Value.NewestEntry, UsualDays = p.Value.UsualDays } : p.Value)), ct);
        return true;
    }

    private async Task<bool> ChangeOneAsync(string id, Func<Channel, Channel> change, CancellationToken ct)
    {
        var found = false;
        await ChangeAsync(channels =>
        {
            found = channels.Any(c => c.Id == id);
            return found ? [.. channels.Select(c => c.Id == id ? change(c) : c)] : channels;
        }, ct);
        return found;
    }

    private Task ChangeAsync(Func<IReadOnlyList<Channel>, IReadOnlyList<Channel>> change, CancellationToken ct) =>
        store.UpdateAsync<ChannelList>(Documents.Channels, current =>
        {
            current ??= ChannelList.Empty;
            var next = change(current.Channels);
            return ReferenceEquals(next, current.Channels) ? current : new ChannelList(next);
        }, ct);
}
