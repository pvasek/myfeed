using YourFeed.Storage;

namespace YourFeed.Core.Access;

/// <summary>Whether a new person has been led through the setup.</summary>
public sealed class SetupDesk(IDocumentStore store)
{
    /// <summary>Also true for someone who already has something to read.</summary>
    public async Task<bool> IsDoneAsync(CancellationToken ct = default) =>
        (await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value.IsSetUp == true || (await store.ListAsync(Documents.EditionsFolder, ct)).Count > 0;

    public Task FinishAsync(CancellationToken ct = default) =>
        store.UpdateAsync<Settings>(Documents.Settings, s => (s ?? new Settings()) with { IsSetUp = true }, ct);
}
