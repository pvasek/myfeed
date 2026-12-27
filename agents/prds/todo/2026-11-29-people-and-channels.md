# People and channels

PRD 3 of 4 for **Your feed**. Builds on "Collect and read" (which holds the glossary) and "Front page".

## Problem Statement

Much of what I follow is people on X, and the X API isn't worth its price for this. Many of those people also write somewhere else, but finding out where is slow, and it's easy to pick the wrong account. I also follow sites that have no feed. And I can't add anything to the app without editing a file.

## Solution

A Sources page where I can add a feed, a site without a feed, a Bluesky or Mastodon account, or an X handle. An X handle is only a name: the app looks for the same person elsewhere, shows what it found with the evidence and the date of the last post, and I confirm. People with no active channel are shown as "Not covered", so the gap is visible. The handles I already follow are loaded from a checked table.

## User Stories

### Adding sources
1. As the owner, I want to paste a site address and have its feed found, so that I don't hunt for feed links.
2. As the owner, I want to see the latest posts of a feed before I add it, so that I know it's the right one.
3. As the owner, I want to add a site that has no feed, so that I can follow news pages.
4. As the owner, I want to preview which links the app would treat as posts on such a site, so that I can tell whether it works.
5. As the owner, I want to add a Bluesky account by handle or profile link, so that I can follow people there.
6. As the owner, I want to add a Mastodon account by full address or profile link, so that I can follow people on any instance.
7. As the owner, I want to be told when I already follow what I'm adding, so that I don't get duplicates.
8. As the owner, I want to remove a source, so that I stop getting its items.
9. As the owner, I want items already collected from a removed source to stay, so that past days don't change.
10. As the owner, I want clear errors when an address can't be read, so that I know what to fix.

### X handles
11. As the owner, I want to paste one or many X handles, so that I can add people I know from X.
12. As the owner, I want the app to look for each person's blog, newsletter, podcast, Bluesky, Mastodon and mirrors, so that I don't have to.
13. As the owner, I want each suggestion to show its evidence and its last post date, so that I can judge it.
14. As the owner, I want to confirm or reject each suggestion, so that a wrong match never enters my feed.
15. As the owner, I want a rejected match never to be suggested again, so that I decide only once.
16. As the owner, I want dormant accounts kept on file without being read, so that they can be offered if they wake up.
17. As the owner, I want unofficial mirrors labelled as such, so that I know whose words arrive by a third party.
18. As the owner, I want to add a channel to a person by hand, so that I can fill what the app couldn't find.
19. As the owner, I want a person with no active channel to be marked "Not covered", so that I can see what I'm missing.
20. As the owner, I want to see the total covered and not covered, so that I can decide about other options.
21. As the owner, I want to paste a long list and come back later, so that I don't wait for it.

### Starting data
22. As the owner, I want my checked handle table imported with its confirmed channels, so that the work isn't repeated.
23. As the owner, I want the known wrong matches imported as rejected, so that they don't come back.
24. As the owner, I want feeds that I already had through my previous reader attached to the right person, so that nothing is followed twice.

### What arrives
25. As a reader, I want a short post that links to an article to join that article's story, so that commentary and source are together.
26. As a reader, I want a short post without a link to appear under its first words, so that it reads naturally.
27. As a reader, I want replies and plain reposts skipped, so that conversations don't fill my page.
28. As a reader, I want a thread by one author to arrive as one item, so that it isn't split.
29. As a reader, I want the same post on two networks to appear once, so that cross-posting doesn't look like wide coverage.
30. As a reader, I want a digest mention to raise the story it refers to, so that what people talk about on X still counts.
31. As a reader, I want the person's name and the network shown on each item, so that I know who said it and where.

### Nitter
32. As the owner, I want Nitter to be available but off, so that I can decide for myself.
33. As the owner, I want the switch to explain that it's unreliable and outside X's terms, so that the choice is informed.
34. As the owner, I want it used only for people with no other active channel, so that traffic stays small.
35. As the owner, I want a failing instance skipped for a day, so that volunteers' servers aren't hammered.
36. As the owner, I want the rest of the app unaffected when Nitter stops working, so that nothing depends on it.

## Implementation Decisions

### Model
- A person has a name, an optional X handle, and channels. A channel has a kind, an address, a state (active, dormant, removed), whether it's an unofficial mirror, and an optional person.
- Suggestions and rejections are documents of their own. The collector writes suggestions and the web app writes decisions, all through the storage module's update operation.

### Channel readers
Each implements the channel reader interface from PRD 1 and uses safe fetch.
- **Bluesky:** the public author feed, without a key and without replies. Reposts are dropped, and a self-thread becomes one item. Checked on 29 November to answer without a key.
- **Mastodon:** public statuses, without replies and boosts. Public statuses are documented as needing no sign-in. Account lookup is documented as needing a token, although one instance answered without it on 29 November. When lookup is refused, the reader falls back to the account's own feed.
- **Site without a feed:** extracts links, keeps those that look like posts, and compares with the seen list. When the layout is unclear, Haiku picks the post links from the page's link list and can only choose among them. The first fetch marks everything as seen. Once a day, and robots rules are respected.
- **Digest:** reads each issue's links and the people it names by X profile link. A mention adds coverage to the story with the same link. It creates no item, apart from the issue itself.
- **Nitter:** off by default. At most twice a day, one request per second in total, only for people with no other active channel. The instance list is a setting. An instance that refuses or rate-limits is skipped for 24 hours.

### Posts as items
- The title is the post's first sentence, shortened. Cross-posts are recognised by author and near-identical text within 24 hours. Coverage counts people, so two channels of one person count once.

### Resolver
- *Changed in December 2026:* one box recognises what is added, strong matches that work are followed without asking, and accounts that no longer work are put aside; see the sources spec.
- Takes a handle and optional name or site, and returns suggestions. **Without X there is no profile to read a name, bio or website from**, so a handle alone is often not enough. Candidates come from three places:
  1. Direct lookups: Bluesky search and likely handles, a set of Mastodon instances, and known mirror naming patterns.
  2. Claude: Opus is asked who the handle probably is and for up to five likely sites or feeds. These are guesses, and each is fetched and checked before it's shown.
  3. What I type.
- A found site is searched for feeds, and for links to other accounts, which are checked in turn.
- Each suggestion carries its evidence: a link from the person's own site or a verified profile link is strong, the same name or handle alone is weak. **Nothing is subscribed without confirmation**, whatever the evidence. A plausible match can belong to someone else or be a squatted name.
- Active means a post in the last 30 days.
- A pasted list becomes a queue that the collector works through, so the page doesn't wait. A single handle is resolved at once.

### Import
- A one-time command reads the handle table and the rejected matches from the seed folder outside the repository. Channels active at the time of the check are subscribed, dormant ones are kept on file, and rejected ones are recorded. Repeating it changes nothing.

### Sources page
- Add box with Feed or site, Bluesky, Mastodon and X handles. People with their channels and last post. Suggestions waiting for me. Not covered. The design's "Connect X account", "X list" and "Newsletter" parts are dropped.

## Testing Decisions

- Good tests give a reader a saved real response and a stopping point, and check the items and the next stopping point.
- **Tested:** the Bluesky, Mastodon, site, digest and Nitter readers, thread and cross-post handling, coverage counting, and both imports. These belong to collecting and edition building.
  - Saved responses come from public accounts that aren't taken from my list, so the repository doesn't reveal whom I follow.
  - Site reader: a layout change, a page with no post links, and a model answer that names a link not on the page.
  - Nitter: off means no request at all. Refusal, rate limit, an instance that returns a bot check instead of a feed.
- **Not tested automatically**, as decided with the owner: the resolver and the Sources page. The resolver's issue carries a manual check that runs it over the imported table without saving, and compares its suggestions with the confirmed and rejected matches.
- Prior art: the feed reader tests from PRD 1.

## Out of Scope

- The official X API and paid X data services.
- X lists, connecting an X account, and running our own Nitter.
- Threads and LinkedIn, which offer no feed the app could read.
- Newsletters by email.
- Monthly recheck of dormant and missing channels (PRD 4).

## Further Notes

- The digest is a newsletter feed that the owner chooses.
- Some feeds publish several posts a day, so screening has to cope with them.
