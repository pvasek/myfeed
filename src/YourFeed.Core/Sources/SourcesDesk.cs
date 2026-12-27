using YourFeed.Storage;

namespace YourFeed.Core.Sources;

public sealed record NewChannel(ChannelKind Kind, string Address, string Title)
{
    public string? PersonId { get; init; }
    public bool IsMirror { get; init; }
    public ChannelState State { get; init; } = ChannelState.Active;
}

public sealed record SourcesPage(IReadOnlyList<PersonView> People, IReadOnlyList<ChannelView> Others);

/// <param name="IsCovered">At least one channel of the person is read.</param>
public sealed record PersonView(Person Person, IReadOnlyList<ChannelView> Channels, bool IsCovered);

public sealed record ChannelView(Channel Channel, ChannelHealth Health);

/// <summary>What the reader follows, and changes to it.</summary>
public sealed class SourcesDesk(IDocumentStore store, TimeProvider clock)
{
    private const int FailuresAtMost = 5;

    private bool IsActive(ChannelView c) => Coverage.IsActive(c.Channel, c.Health, Now);

    private DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Everyone and everything followed. What the app has put aside isn't part of it.</summary>
    public async Task<SourcesPage> PageAsync(CancellationToken ct = default)
    {
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var people = ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People.Where(p => !p.IsRemoved).ToList();
        var channels = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
            .Where(c => c.State is ChannelState.Active or ChannelState.Archived)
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

    /// <summary>
    /// Stops following someone everywhere. Their places are only put aside, so that following them again brings these back,
    /// except the ones that were removed one by one.
    /// </summary>
    public async Task<bool> RemovePersonAsync(string id, CancellationToken ct = default)
    {
        Person? person = null;
        await store.UpdateAsync<PeopleList>(Documents.People, current =>
        {
            current ??= PeopleList.Empty;
            person = current.People.FirstOrDefault(p => p.Id == id && !p.IsRemoved);
            return person is null ? current : new PeopleList([.. current.People.Select(p => p.Id == id ? p with { IsRemoved = true } : p)]);
        }, ct);
        if (person is null) return false;
        if (person.XHandle is { } handle) await new XDesk(store, clock).RemoveAsync(handle, ct);
        await ChangeAsync(channels => [.. channels.Select(c => c.PersonId == id && c.State == ChannelState.Active ? c with { State = ChannelState.Dormant } : c)], ct);
        return true;
    }

    /// <summary>
    /// Puts accounts aside that stand in for someone's X and no longer do: read, but without a post in 60 days, or failing five
    /// times in a row.
    /// </summary>
    public async Task<int> PutAsideAsync(CancellationToken ct = default)
    {
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        bool IsOver(Channel c) => c.State == ChannelState.Active && Coverage.IsAccount(c.Kind) && health.Of(c.Id) is var h
            && (h.Failures >= FailuresAtMost || (h.LastSuccess is not null && !Coverage.Works(c.Kind, h.NewestEntry, Now)));
        var count = 0;
        await ChangeAsync(channels =>
        {
            count = channels.Count(IsOver);
            return count == 0 ? channels : [.. channels.Select(c => IsOver(c) ? c with { State = ChannelState.Dormant } : c)];
        }, ct);
        return count;
    }

    /// <summary>Reads channels again that had been put aside, the next time at once.</summary>
    public async Task BringBackAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        await ChangeAsync(channels => [.. channels.Select(c => c.State == ChannelState.Dormant && ids.Contains(c.Id) ? c with { State = ChannelState.Active } : c)], ct);
        // What was known about it is from before.
        await store.UpdateAsync<HealthList>(Documents.Health, h => new HealthList((h ?? HealthList.Empty).Channels.Where(p => !ids.Contains(p.Key)).ToDictionary()), ct);
    }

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
