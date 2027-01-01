namespace MyFeed.Core.Editing;

/// <summary>A group of items about the same thing.</summary>
public sealed record Story(string Id, string Title, string Subtitle, string Topic, bool Developing, IReadOnlyList<StorySource> Sources)
{
    public bool NeedsAction { get; init; }
    public string? Image { get; init; }
    public Summary? Summary { get; init; }
    public string Reason { get; init; } = "";
    public DateTimeOffset FirstSeen { get; init; }
    public DateTimeOffset Updated { get; init; }
}

public sealed record StorySource(
    string ItemId, string ChannelId, string Outlet, string Title, string? Link, string Excerpt, DateTimeOffset Published, DateTimeOffset Added, bool IsPost);

/// <summary>One build of the front page: the stories that are new or have gained something, in order.</summary>
public sealed record Edition(DateTimeOffset Slot, DateTimeOffset Built, IReadOnlyList<Tile> Tiles, IReadOnlyList<LeftOutItem> LeftOut)
{
    public static readonly Edition Empty = new(default, default, [], []);
}

/// <summary>Everything the front page shows of a story.</summary>
public sealed record Tile(string StoryId, string Title, string Subtitle, string Topic, int Posts, bool Developing, bool NeedsAction)
{
    /// <summary>The items this edition added to the story.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];
    public IReadOnlyList<string> Outlets { get; init; } = [];
    public string? Image { get; init; }

    /// <summary>The original, for a story with one source.</summary>
    public string? Link { get; init; }

    /// <summary>The story was in an earlier edition.</summary>
    public bool Updated { get; init; }
    public DateTimeOffset Newest { get; init; }
    public string Reason { get; init; } = "";
}

public sealed record LeftOutItem(string ItemId, string Title, string? Link, string Outlet, string Reason, string Category);

/// <summary>Where items went: to a story, or nowhere when they were left out.</summary>
public sealed record PlacedItems(IReadOnlyDictionary<string, PlacedItems.Place> Items)
{
    public sealed record Place(string? StoryId, DateTimeOffset At)
    {
        /// <summary>For an item that only repeats a source: the version of the story that already had it.</summary>
        public DateTimeOffset? Since { get; init; }

        /// <summary>It waits since then, because the reader had too much to read. It can still come into an edition.</summary>
        public bool Held { get; init; }
    }

    public static readonly PlacedItems Empty = new(new Dictionary<string, Place>());
}

/// <summary>A finished edition that is being written. A crash in between continues from here.</summary>
public sealed record EditionDraft(string Name, Edition Edition, IReadOnlyList<Story> Stories, PlacedItems Placed, LinkIndex Links, bool Applied);
