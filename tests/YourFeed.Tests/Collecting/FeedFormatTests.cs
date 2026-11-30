using System.Text;
using YourFeed.Channels;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Tests.Collecting;

public class FeedFormatTests
{
    private static readonly Uri Address = new("https://example.com/blog/feed");

    private static IReadOnlyList<Entry> Parse(string content) => FeedParser.Parse(Encoding.UTF8.GetBytes(content), Address);

    private static IReadOnlyList<Entry> Saved(string name) =>
        FeedParser.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Saved", "feeds", name)), Address);

    private static Entry Only(string item) => Assert.Single(Parse($"<rss version=\"2.0\"><channel>{item}</channel></rss>"));

    [Theory]
    [InlineData("rss2.xml")]
    [InlineData("atom.xml")]
    [InlineData("rdf.xml")]
    [InlineData("feed.json")]
    public void A_saved_real_feed_of_each_format_yields_complete_entries(string name)
    {
        var entries = Saved(name);

        Assert.Equal(2, entries.Count);
        Assert.Equal(2, entries.Select(e => e.SourceId).Distinct().Count());
        Assert.All(entries, e =>
        {
            Assert.NotEqual("", e.Title);
            Assert.StartsWith("https://", e.Link);
            Assert.NotNull(e.Published);
            Assert.DoesNotContain("<", e.Title + e.Excerpt);
        });
    }

    [Fact]
    public void The_declared_encoding_is_respected()
    {
        var xml = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><item><guid>1</guid><title>Café</title></item></channel></rss>";
        Assert.Equal("Café", Assert.Single(FeedParser.Parse(Encoding.Latin1.GetBytes(xml), Address)).Title);
    }

    [Fact]
    public void External_entities_are_never_read()
    {
        var secret = Path.GetTempFileName();
        File.WriteAllText(secret, "SECRET");
        var xml = $"<!DOCTYPE rss [<!ENTITY x SYSTEM \"file://{secret}\">]><rss><channel><item><guid>1</guid><title>a &x; b</title></item></channel></rss>";
        try { Assert.DoesNotContain("SECRET", string.Concat(Parse(xml).Select(e => e.Title))); }
        catch (FetchException) { }
        finally { File.Delete(secret); }
    }

    [Fact]
    public void Entities_that_expand_without_end_are_refused_quickly()
    {
        var bomb = "<!DOCTYPE r [<!ENTITY a \"aaaaaaaaaa\">" + string.Concat(Enumerable.Range(1, 9).Select(i =>
            $"<!ENTITY {(char)('a' + i)} \"{string.Concat(Enumerable.Repeat($"&{(char)('a' + i - 1)};", 10))}\">")) + "]><rss><channel><item><title>&j;</title></item></channel></rss>";
        Assert.Throws<FetchException>(() => Parse(bomb));
    }

    [Fact]
    public void A_harmless_document_type_does_not_stop_a_feed() =>
        Assert.Single(Parse("<!DOCTYPE rss PUBLIC \"-//Netscape//DTD RSS 0.91//EN\" \"http://x.example/rss.dtd\"><rss><channel><item><guid>1</guid><title>T</title></item></channel></rss>"));

    [Fact]
    public void A_missing_identifier_falls_back_to_the_link() =>
        Assert.Equal("https://example.com/a", Only("<item><title>T</title><link>https://example.com/a</link></item>").SourceId);

    [Fact]
    public void Without_identifier_and_link_the_title_identifies_the_entry()
    {
        var a = Only("<item><title>One</title></item>");
        var b = Only("<item><title>Two</title></item>");
        Assert.NotEqual(a.SourceId, b.SourceId);
        Assert.Equal(a.SourceId, Only("<item><title>One</title></item>").SourceId);
    }

    [Fact]
    public void An_entry_with_nothing_to_show_is_skipped() =>
        Assert.Empty(Parse("<rss><channel><item><guid>1</guid></item></channel></rss>"));

    [Fact]
    public void An_entry_without_a_title_is_shown_under_its_first_words() =>
        Assert.Equal("Some text.", Only("<item><guid>1</guid><description>&lt;p&gt;Some text.&lt;/p&gt;</description></item>").Title);

    [Fact]
    public void A_permalink_identifier_serves_as_the_link() =>
        Assert.Equal("https://example.com/p", Only("<item><guid isPermaLink=\"true\">https://example.com/p</guid><title>T</title></item>").Link);

    [Theory]
    [InlineData("/a", "https://example.com/a")]
    [InlineData("a", "https://example.com/blog/a")]
    [InlineData("//other.example/a", "https://other.example/a")]
    [InlineData("  https://example.com/a \n", "https://example.com/a")]
    public void Relative_links_become_absolute(string link, string expected) =>
        Assert.Equal(expected, Only($"<item><guid>1</guid><title>T</title><link>{link}</link></item>").Link);

    [Fact]
    public void An_atom_base_address_is_used_for_relative_links()
    {
        var entry = Assert.Single(Parse("""<feed xmlns="http://www.w3.org/2005/Atom" xml:base="https://base.example/x/"><entry><id>1</id><title>T</title><link href="a"/></entry></feed>"""));
        Assert.Equal("https://base.example/x/a", entry.Link);
    }

    [Theory]
    [InlineData("Fri, 27 Nov 2026 10:00:00 GMT")]
    [InlineData("Fri, 27 Nov 2026 10:00:00 +0000")]
    [InlineData("Fri, 27 Nov 2026 12:00:00 +0200")]
    [InlineData("Fri, 27 Nov 2026 05:00:00 EST")]
    [InlineData("Fri, 27 Nov 2026 02:00:00 PST")]
    [InlineData("Fri, 27 Nov 2026 06:00:00 EDT")]
    [InlineData("Fri, 27 Nov 2026 03:00:00 PDT")]
    [InlineData("Thu, 27 Nov 2026 10:00:00 GMT")] // the wrong weekday
    [InlineData("27 Nov 2026 10:00 GMT")]
    [InlineData("27 Nov 26 10:00:00 UT")]
    [InlineData("Friday, 27 November 2026 10:00:00 GMT")]
    [InlineData("2026-11-27T10:00:00Z")]
    [InlineData("2026-11-27T12:00:00+02:00")]
    [InlineData("2026-11-27T10:00:00.123456789Z")]
    [InlineData("2026-11-27 10:00:00")]
    [InlineData(" 2026-11-27T10:00Z ")]
    public void Dates_in_common_and_broken_forms_are_read(string date)
    {
        var read = Only($"<item><guid>1</guid><title>T</title><pubDate>{date}</pubDate></item>").Published;
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), read!.Value.AddTicks(-(read.Value.Ticks % TimeSpan.TicksPerSecond)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("0000-00-00T00:00:00Z")]
    [InlineData("Mon, 01 Jan 0001 00:00:00 +0000")]
    public void A_date_that_makes_no_sense_is_no_date(string date) =>
        Assert.Null(Only($"<item><guid>1</guid><title>T</title><pubDate>{date}</pubDate></item>").Published);

    [Fact]
    public void A_date_is_also_found_under_dublin_core() =>
        Assert.NotNull(Only("<item xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><guid>1</guid><title>T</title><dc:date>2026-11-27T10:00:00Z</dc:date></item>").Published);

    [Theory]
    [InlineData("\n\n  <?xml version=\"1.0\"?><rss><channel><item><guid>1</guid><title>T</title></item></channel></rss>")]
    [InlineData("﻿<rss><channel><item><guid>1</guid><title>T</title></item></channel></rss>")]
    [InlineData("<rss><channel><item><guid>1</guid><title>T\u0001\u000B</title></item></channel></rss>")]
    [InlineData("<rss><channel><item><guid>1</guid><title>T &nbsp;</title></item></channel></rss>")]
    [InlineData("<rss><channel><item><guid>1</guid><title>T &#x8;</title></item></channel></rss>")]
    public void Slightly_damaged_feeds_are_still_read(string content) => Assert.Equal("T", Assert.Single(Parse(content)).Title);

    [Theory]
    [InlineData("")]
    [InlineData("not a feed")]
    [InlineData("<rss><channel><item>")]
    [InlineData("<html><body>Please enable JavaScript</body></html>")]
    [InlineData("{\"hello\":1}")]
    [InlineData("{broken")]
    [InlineData("[]")]
    public void Anything_else_fails_with_a_plain_message(string content) =>
        Assert.Contains("not a feed", Assert.Throws<FetchException>(() => Parse(content)).Message);

    [Fact]
    public void An_empty_feed_is_a_feed() => Assert.Empty(Parse("<rss version=\"2.0\"><channel><title>T</title></channel></rss>"));

    [Fact]
    public void A_json_entry_may_lack_almost_everything()
    {
        var entry = Assert.Single(Parse("""{"version":"https://jsonfeed.org/version/1.1","items":[{"id":7,"content_text":"Hello there"},{}]}"""));
        Assert.Equal(("7", "Hello there", null), (entry.SourceId, entry.Title, entry.Link));
    }

    [Fact]
    public void At_most_a_thousand_entries_are_read() =>
        Assert.Equal(1000, Parse("<rss><channel>" + string.Concat(Enumerable.Range(0, 1500).Select(i => $"<item><guid>{i}</guid><title>T</title></item>")) + "</channel></rss>").Count);
}
