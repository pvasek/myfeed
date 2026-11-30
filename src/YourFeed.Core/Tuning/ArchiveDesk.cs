using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

/// <summary>The channels of the last bulk archiving, for its undo.</summary>
public sealed record LastArchive(IReadOnlyList<string> Channels);

/// <summary>Puts channels away that bring nothing any more.</summary>
public sealed class ArchiveDesk(IDocumentStore store, TimeProvider clock)
{
    public Task<bool> ArchiveAsync(string id, CancellationToken ct = default) => OneAsync(id, ChannelState.Active, ChannelState.Archived, ct);

    public Task<bool> RestoreAsync(string id, CancellationToken ct = default) => OneAsync(id, ChannelState.Archived, ChannelState.Active, ct);

    /// <summary>Archives everything silent for over three years or broken.</summary>
    public async Task<int> ArchiveDeadAsync(CancellationToken ct = default)
    {
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var now = clock.GetUtcNow();
        var dead = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
            .Where(c => c.State == ChannelState.Active && ChannelHealthGroups.Of(health.Of(c.Id), now) is (HealthGroup.Silent or HealthGroup.Broken))
            .Select(c => c.Id).ToList();
        // Remembered first: undoing something that didn't happen does no harm.
        await store.UpdateAsync<LastArchive>(Documents.LastArchive, _ => new LastArchive(dead), ct);
        return (await MoveAsync(dead, ChannelState.Active, ChannelState.Archived, ct)).Count;
    }

    /// <summary>Restores those of the last bulk archiving that are still archived.</summary>
    public async Task<int> UndoAsync(CancellationToken ct = default)
    {
        var last = (await store.ReadAsync<LastArchive>(Documents.LastArchive, ct))?.Value.Channels ?? [];
        var restored = await MoveAsync(last, ChannelState.Archived, ChannelState.Active, ct);
        if (last.Count > 0) await store.UpdateAsync<LastArchive>(Documents.LastArchive, _ => new LastArchive([]), ct);
        return restored.Count;
    }

    private async Task<bool> OneAsync(string id, ChannelState from, ChannelState to, CancellationToken ct) => (await MoveAsync([id], from, to, ct)).Count == 1;

    private async Task<IReadOnlyList<string>> MoveAsync(IReadOnlyCollection<string> ids, ChannelState from, ChannelState to, CancellationToken ct)
    {
        List<string> moved = [];
        await store.UpdateAsync<ChannelList>(Documents.Channels, current =>
        {
            current ??= ChannelList.Empty;
            moved = [.. current.Channels.Where(c => c.State == from && ids.Contains(c.Id)).Select(c => c.Id)];
            return moved.Count == 0 ? current : new ChannelList([.. current.Channels.Select(c => moved.Contains(c.Id) ? c with { State = to } : c)]);
        }, ct);
        // A restored channel is tried at once, however long it had been told to wait.
        if (to == ChannelState.Active && moved.Count > 0)
            await store.UpdateAsync<HealthList>(Documents.Health, h => new HealthList((h ?? HealthList.Empty).Channels
                .ToDictionary(p => p.Key, p => moved.Contains(p.Key) ? p.Value with { NotBefore = null } : p.Value)), ct);
        return moved;
    }
}
