using System.Text.RegularExpressions;
using YourFeed.Core;
using YourFeed.Core.Collecting;

namespace YourFeed.Channels.Social;

/// <param name="Root">The first post of the thread this belongs to. A post that starts one, or stands alone, is its own.</param>
public sealed record Post(string Id, string Root, string Text, DateTimeOffset? At, string Address)
{
    /// <summary>What the post is about, when it points somewhere else.</summary>
    public string? Link { get; init; }
    public string? LinkTitle { get; init; }
    public string? Image { get; init; }
}

public static partial class Posts
{
    private const int TitleLength = 120;

    /// <summary>One entry per thread, in the order in which the threads are listed.</summary>
    public static IReadOnlyList<Entry> ToEntries(IEnumerable<Post> posts) => [.. posts.GroupBy(p => p.Root).Select(ToEntry).OfType<Entry>()];

    private static Entry? ToEntry(IGrouping<string, Post> thread)
    {
        var posts = thread.OrderBy(p => p.At).ToList();
        var first = posts.FirstOrDefault(p => p.Id == thread.Key) ?? posts[0];
        var text = string.Join("\n\n", posts.Select(p => p.Text.Trim()).Where(t => t != ""));
        var link = posts.FirstOrDefault(p => p.Link is not null);
        var title = text != "" ? TitleOf(text) : PlainText.Clean(link?.LinkTitle, TitleLength);
        if (title == "") return null;
        return new Entry(thread.Key, title, link?.Link ?? first.Address, PlainText.Clean(text, 600), first.At)
        {
            IsPost = true, PostLink = first.Address, Image = posts.Select(p => p.Image).FirstOrDefault(i => i is not null),
            FullText = text == "" ? null : PlainText.Shorten(text, Article.MaxText),
        };
    }

    private static string TitleOf(string text) => PlainText.Clean(SentenceEnd().Split(text.Trim())[0], TitleLength);

    // A small letter or a digit after a full stop means an ordinal or an abbreviation, not a new sentence.
    [GeneratedRegex(@"\n|(?<=[.!?])\s+(?![\p{Ll}\d])")]
    private static partial Regex SentenceEnd();
}
