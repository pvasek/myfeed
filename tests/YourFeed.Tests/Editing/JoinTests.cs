using YourFeed.Core;
using YourFeed.Core.Editing;

namespace YourFeed.Tests.Editing;

public class JoinTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static Item Item(string id, string? link, string? title = null, int hoursAgo = 0, bool post = false, string channel = "c") =>
        new(id, channel, title ?? "Title of " + id, link, "", Now.AddHours(-hoursAgo), Now) { IsPost = post };

    private static IReadOnlyList<JoinedItem> Join(params Item[] items) => Joining.Join(items, LinkIndex.Empty).Items;

    private static string Shape(IEnumerable<JoinedItem> joined) =>
        string.Join(" | ", joined.Select(j => string.Join("+", j.All.Select(i => i.Id))));

    [Theory]
    [InlineData("https://example.com/a", "http://example.com/a")]
    [InlineData("https://example.com/a", "https://www.example.com/a/")]
    [InlineData("https://example.com/a", "https://example.com/a#comments")]
    [InlineData("https://example.com/a", "https://EXAMPLE.com:443/a")]
    [InlineData("https://example.com/a", "https://example.com/a?utm_source=x&utm_medium=feed&UTM_Campaign=y")]
    [InlineData("https://example.com/a?id=1", "https://example.com/a?utm_source=x&id=1&fbclid=z&gclid=q&mc_cid=1&mc_eid=2")]
    [InlineData("https://example.com/a?b=2&a=1", "https://example.com/a?a=1&b=2")]
    [InlineData("https://example.com/a", "https://example.com/a?ref=newsletter")]
    [InlineData("https://example.com/caf%C3%A9", "https://example.com/café")]
    public void The_same_page_under_different_addresses_is_one_entry(string one, string other) =>
        Assert.Equal("1+2", Shape(Join(Item("1", one, hoursAgo: 2), Item("2", other, hoursAgo: 1))));

    [Theory]
    [InlineData("https://example.com/a", "https://example.com/b")]
    [InlineData("https://example.com/a?id=1", "https://example.com/a?id=2")]
    [InlineData("https://example.com/a", "https://other.example/a")]
    [InlineData("https://example.com/A", "https://example.com/a")]
    public void Different_pages_stay_apart(string one, string other) =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", one, hoursAgo: 2), Item("2", other, hoursAgo: 1))));

    [Fact]
    public void Three_appearances_are_one_entry() =>
        Assert.Equal("1+2+3", Shape(Join(
            Item("1", "https://example.com/a", hoursAgo: 3), Item("2", "https://example.com/a/", hoursAgo: 2), Item("3", "https://example.com/a?utm_source=x", hoursAgo: 1))));

    [Theory]
    [InlineData("A long title about something", "a  long title about SOMETHING")]
    [InlineData("A long title about something", "A long title about something!")]
    [InlineData("A long title – about something", "A long title - about something")]
    public void The_same_title_on_the_same_site_is_one_entry(string one, string other) =>
        Assert.Equal("1+2", Shape(Join(Item("1", "https://example.com/a", one, 2), Item("2", "https://example.com/b", other, 1))));

    [Fact]
    public void The_same_title_on_different_sites_stays_apart() =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", "https://example.com/a", "A long title about something", 2), Item("2", "https://other.example/b", "A long title about something", 1))));

    [Fact]
    public void Similar_titles_stay_apart() =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", "https://example.com/a", "Release notes for version 10.1", 2), Item("2", "https://example.com/b", "Release notes for version 10.2", 1))));

    [Fact]
    public void A_short_recurring_title_stays_apart() =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", "https://example.com/a", "Links", 2), Item("2", "https://example.com/b", "Links", 1))));

    [Fact]
    public void The_same_title_days_apart_stays_apart() =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", "https://example.com/a", "This week in programming", 24 * 7), Item("2", "https://example.com/b", "This week in programming", 1))));

    [Fact]
    public void Entries_without_a_link_stay_apart() =>
        Assert.Equal("1 | 2", Shape(Join(Item("1", null, "The same words in both posts", 2), Item("2", null, "The same words in both posts", 1))));

    [Fact]
    public void A_post_attaches_to_the_article_it_links_to_even_when_the_post_came_first() =>
        Assert.Equal("article+post", Shape(Join(
            Item("post", "https://example.com/a", "Look at this", 5, post: true), Item("article", "https://example.com/a", "The article", 1))));

    [Fact]
    public void Two_posts_about_the_same_page_are_one_entry_led_by_the_first() =>
        Assert.Equal("early+late", Shape(Join(
            Item("late", "https://example.com/a", post: true, hoursAgo: 1), Item("early", "https://example.com/a", post: true, hoursAgo: 5))));

    [Fact]
    public void A_post_attaches_to_an_article_collected_up_to_sixty_days_earlier()
    {
        var earlier = Joining.Join([Item("article", "https://example.com/a") with { Collected = Now.AddDays(-59) }], LinkIndex.Empty).Index;

        var joined = Assert.Single(Joining.Join([Item("post", "https://example.com/a?utm_source=x", post: true)], earlier).Items);

        Assert.Equal(("post", "article"), (joined.Lead.Id, joined.EarlierItem));
    }

    [Fact]
    public void After_sixty_days_an_article_is_forgotten()
    {
        var earlier = Joining.Join([Item("article", "https://example.com/a") with { Collected = Now.AddDays(-61) }], LinkIndex.Empty).Index;
        Assert.Null(Joining.Join([Item("post", "https://example.com/a", post: true)], earlier).Items.Single().EarlierItem);
    }

    [Fact]
    public void The_index_points_to_the_first_item_with_a_link_and_not_to_itself()
    {
        var first = Joining.Join([Item("a", "https://example.com/a")], LinkIndex.Empty).Index;
        var again = Joining.Join([Item("a", "https://example.com/a")], first);
        Assert.Null(again.Items.Single().EarlierItem);

        var second = Joining.Join([Item("b", "https://example.com/a")], again.Index);
        Assert.Equal("a", Joining.Join([Item("c", "https://example.com/a")], second.Index).Items.Single().EarlierItem);
    }

    [Fact]
    public void Entries_keep_the_order_of_their_first_item() =>
        Assert.Equal("1+3 | 2", Shape(Join(Item("1", "https://example.com/a", hoursAgo: 3), Item("2", "https://example.com/b", hoursAgo: 2), Item("3", "https://example.com/a", hoursAgo: 1))));
}
