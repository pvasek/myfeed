using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

public record Counter(int Value);

/// <summary>What every document store guarantees. Each implementation runs all of these.</summary>
public abstract class DocumentStoreTests
{
    protected abstract IDocumentStore Store { get; }

    [Fact]
    public async Task A_created_document_can_be_read_back()
    {
        await Store.TryCreateAsync("a/b.json", new Counter(3));

        var read = await Store.ReadAsync<Counter>("a/b.json");

        Assert.Equal(new Counter(3), read!.Value);
    }

    [Fact]
    public async Task A_document_that_does_not_exist_reads_as_nothing() =>
        Assert.Null(await Store.ReadAsync<Counter>("missing.json"));

    [Fact]
    public async Task Creating_a_document_that_exists_changes_nothing()
    {
        await Store.TryCreateAsync("x.json", new Counter(1));

        var created = await Store.TryCreateAsync("x.json", new Counter(2));

        Assert.False(created);
        Assert.Equal(1, (await Store.ReadAsync<Counter>("x.json"))!.Value.Value);
    }

    [Fact]
    public async Task A_replace_with_the_current_tag_is_saved()
    {
        await Store.TryCreateAsync("x.json", new Counter(1));
        var read = await Store.ReadAsync<Counter>("x.json");

        Assert.True(await Store.TryReplaceAsync("x.json", new Counter(2), read!.Tag));
        Assert.Equal(2, (await Store.ReadAsync<Counter>("x.json"))!.Value.Value);
    }

    [Fact]
    public async Task A_replace_with_an_old_tag_changes_nothing()
    {
        await Store.TryCreateAsync("x.json", new Counter(1));
        var old = await Store.ReadAsync<Counter>("x.json");
        await Store.TryReplaceAsync("x.json", new Counter(2), old!.Tag);

        Assert.False(await Store.TryReplaceAsync("x.json", new Counter(3), old.Tag));
        Assert.Equal(2, (await Store.ReadAsync<Counter>("x.json"))!.Value.Value);
    }

    [Fact]
    public async Task Concurrent_updates_all_take_effect()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Store.UpdateAsync<Counter>("x.json", c => new Counter((c?.Value ?? 0) + 1))));

        Assert.Equal(20, (await Store.ReadAsync<Counter>("x.json"))!.Value.Value);
    }

    [Fact]
    public async Task Appended_records_are_read_back_in_order()
    {
        await Store.AppendAsync("log.jsonl", [new Entry("1", "a"), new Entry("2", "b")]);
        await Store.AppendAsync("log.jsonl", [new Entry("3", "c")]);

        Assert.Equal(["a", "b", "c"], (await Store.ReadLogAsync<Entry>("log.jsonl")).Select(e => e.Text));
    }

    [Fact]
    public async Task A_log_that_does_not_exist_is_empty() =>
        Assert.Empty(await Store.ReadLogAsync<Entry>("missing.jsonl"));

    [Fact]
    public async Task The_latest_record_with_an_id_wins_and_keeps_its_place()
    {
        await Store.AppendAsync("log.jsonl", [new Entry("1", "a"), new Entry("2", "b"), new Entry("1", "newer")]);

        Assert.Equal(["newer", "b"], (await Store.ReadLogAsync<Entry>("log.jsonl")).Select(e => e.Text));
    }

    public sealed record Entry(string Id, string Text) : ILogRecord;

    [Fact]
    public async Task Documents_are_listed_by_prefix_in_name_order()
    {
        foreach (var name in new[] { "editions/2026-11-28T18.json", "editions/2026-11-28T06.json", "stories/1.json" })
            await Store.TryCreateAsync(name, new Counter(0));

        Assert.Equal(["editions/2026-11-28T06.json", "editions/2026-11-28T18.json"], await Store.ListAsync("editions/"));
        Assert.Equal([], await Store.ListAsync("nothing/"));
    }

    [Theory]
    [InlineData("../outside.json")]
    [InlineData("a/../../outside.json")]
    [InlineData("/etc/passwd")]
    [InlineData("a\\b.json")]
    [InlineData("")]
    public async Task Names_that_could_leave_the_store_are_refused(string name) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store.ReadAsync<Counter>(name));

    [Fact]
    public async Task Only_one_holder_has_a_lease_until_it_is_released()
    {
        var first = await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(60));
        Assert.NotNull(first);
        Assert.Null(await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(60)));

        await first.ReleaseAsync();

        Assert.NotNull(await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public async Task A_held_lease_can_be_renewed_and_a_released_one_cannot()
    {
        var lease = (await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(60)))!;
        Assert.True(await lease.TryRenewAsync());

        await lease.ReleaseAsync();

        Assert.False(await lease.TryRenewAsync());
    }

    [Fact]
    public async Task A_lease_left_by_a_crash_expires_and_its_old_holder_cannot_renew_it()
    {
        var crashed = (await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(15)))!;
        await Pass(TimeSpan.FromSeconds(16));

        Assert.NotNull(await Store.TryAcquireLeaseAsync("lock", TimeSpan.FromSeconds(60)));
        Assert.False(await crashed.TryRenewAsync());
    }

    protected virtual Task Pass(TimeSpan time) => Task.Delay(time);

    [Fact]
    public async Task A_file_is_stored_as_it_is_and_only_once()
    {
        Assert.Null(await Store.ReadBytesAsync("images/x.jpg"));
        Assert.True(await Store.TryCreateBytesAsync("images/x.jpg", [1, 2, 255, 0]));
        Assert.False(await Store.TryCreateBytesAsync("images/x.jpg", [9]));
        Assert.Equal([1, 2, 255, 0], await Store.ReadBytesAsync("images/x.jpg"));
    }
}
