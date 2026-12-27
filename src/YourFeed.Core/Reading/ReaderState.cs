using YourFeed.Core.Editing;
using YourFeed.Storage;

namespace YourFeed.Core.Reading;

/// <summary>Where the reader is.</summary>
public sealed record ReaderState
{
    /// <summary>The slot of the last edition the reader has finished with.</summary>
    public DateTimeOffset? Boundary { get; init; }

    /// <summary>Where the boundary was before it was moved by hand. Present while that can be undone.</summary>
    public BeforeMark? Undo { get; init; }

    /// <summary>The slot of the newest edition shown in the current visit.</summary>
    public DateTimeOffset? Shown { get; init; }

    public DateTimeOffset LastActivity { get; init; }

    /// <summary>Saved stories and kept items, with the time.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Saved { get; init; } = new Dictionary<string, DateTimeOffset>();
    public IReadOnlyDictionary<string, DateTimeOffset> Kept { get; init; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>1 for more like this, -1 for less.</summary>
    public IReadOnlyDictionary<string, int> Feedback { get; init; } = new Dictionary<string, int>();

    /// <summary>The stories that were opened, each in the version that was seen.</summary>
    public IReadOnlyDictionary<string, Opening> Read { get; init; } = new Dictionary<string, Opening>();

    /// <summary>The items whose original was opened, with the time.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> ReadItems { get; init; } = new Dictionary<string, DateTimeOffset>();

    public sealed record Opening(DateTimeOffset Version, DateTimeOffset At);

    /// <summary>A story that gained something after it was opened is not read.</summary>
    public bool HasRead(string storyId, DateTimeOffset version) => Read.TryGetValue(storyId, out var opening) && opening.Version >= version;

    /// <summary>An item is read when its original was opened, or its story in a version that had it.</summary>
    public bool HasReadItem(string itemId, PlacedItems.Place? place) =>
        ReadItems.ContainsKey(itemId) || (place?.StoryId is { } story && HasRead(story, place.Since ?? place.At));

    public sealed record BeforeMark(DateTimeOffset? Boundary);

    private static readonly TimeSpan VisitEndsAfter = TimeSpan.FromHours(4);

    /// <summary>A visit that was simply left counts as read once a new one starts.</summary>
    public ReaderState At(DateTimeOffset now) =>
        Shown is not null && now - LastActivity > VisitEndsAfter && !(Boundary >= Shown) ? this with { Boundary = Shown, Undo = null } : this;
}

/// <summary>Something the reader did. The subject is a story or an item.</summary>
public sealed record ReaderEvent(string Id, DateTimeOffset At, string Kind, string Subject) : ILogRecord;
