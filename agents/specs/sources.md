# Sources

## People and channels
- A **person** has a name and an optional X handle. A **channel** is one place to read, belongs to a person or to nobody, and is active, dormant (put aside by the app), archived or removed (both by the reader). All stay known, so items keep their source's name; adding one again brings nothing old.
- A person is **covered** when a channel of theirs is active and, as far as is known, has posted in the last 30 days.
- Channels are recognised by kind and address, however the address is written.
- A mirror is marked as one. A feed can be marked as a digest.

## Channel readers
- **Feed:** see [Collecting](collecting.md).
- **Bluesky:** the public API, without a key. Reposts and replies to others are skipped.
- **Mastodon:** the instance's public API. When looking an account up is refused, the account's own feed. Boosts and replies to others are skipped.
- **Posts:** a thread by one author is one entry, identified by its first post. The title is the first sentence (a full stop before a small letter or a digit doesn’t end it), at most 120 characters, or the link card's title. The entry's link is what the post points to, outside its network, or else the post. The post itself stays known as well.
- **Site without a feed:** links in the page's content, on the same host, with at least 15 characters of text, that aren't navigation, tags, pagination or legal pages. Three or more below the page's own path are the posts; otherwise Haiku chooses among the page's links, and can't name any other. Once a day. The site's robots rules are respected. The first fetch marks everything as seen. More than ten unknown links at once are a change of layout and mark as seen too.
- **Nitter** (off unless switched on): people with a proper X handle who aren't covered. Each at most twice a day, one request at a time with a second before each. An instance that fails, refuses or sends a bot check is left alone for 24 hours, and the next is tried. Reposts and replies are skipped. Nitter channels aren't stored; they follow from the people.

- **X** (needs the reader's own X token and people listed under Sources): the official API, with an app-only token, for exactly the listed people, whether or not they are covered elsewhere. Like Nitter channels, these aren't stored. Reposts and replies, also to oneself, are not asked for. Pictures come only from link cards.
  - Every post returned costs $0.005 and every account looked up $0.01, once. A read asks for what is new since the last good one: a day back the first time, at most three days later on, the newest first.
  - Limits: dollars a month (20 unless changed) and posts of one person a day (10; at least 5, as X returns no fewer). A read that could pass either isn't made. What was paid for is logged by month (UTC). The limit is the app's own count; the hard limit is set at X.
  - A refused token, missing credit or too many requests stop reading X for that run. An account that isn't there is looked for again after 30 days.
  - Listed people count as covered and aren't read through Nitter. Taking someone off the list keeps their items and their name.

## What arrives in editions
- The same words by one person on two networks within 24 hours are one entry (at least 30 characters, links and punctuation aside, one may be cut short).
- **Coverage** counts people; a channel of nobody counts for itself.
- **Digests:** links in an issue are stored by link key, and people by their X handle. Each issue of the last seven days that points to a page adds one to its coverage for grouping, and moves its story up three places on the front page, also when the digest comes after the story. A mention creates no item.
- A post's article text is its own words, followed by the text of the page it points to.

## The Sources page
- **One box** takes everything, and the server finds out what it is, in this order: X handles (plain, with an at sign, or as links; many at once), a Bluesky account (`name.bsky.social`, `@name.example` or a link), a Mastodon account (`@name@host` or a link whose host answers as Mastodon), a feed or a site with one, and last a site without a feed. Something that can't be followed is explained.
- A single find is followed at once and shown with its latest posts. Of several feeds the reader chooses; feeds of comments and the same posts in another format are left out.
- **An X handle** is read on X from then on, and the person's other places are looked for ([the resolver](#the-resolver)): for one handle at once, for several in the next runs, 20 in each. A handle leaves the queue only after what was found is stored. Several words without any at sign, link, comma or line break are refused, because a sentence would add people who cost money.
- **The list** has one line for each person and each other source, with the types of all places where it is read. It can be narrowed to All, Feeds, Sites, X, and Bluesky, Mastodon and "Not read" when there are any. "Not read" has archived sources and people of whom no place works.
- Someone who is removed is no longer read anywhere. Following them again brings their places back, except those removed one by one.

## Accounts that no longer work
A Bluesky or Mastodon account stands in for someone's X, and many were given up. After every run, one without a post in 60 days, or that failed five times in a row, is put aside: it is no longer read and not on the page. Once a month each is looked at, and one that posts again comes back by itself. Feeds are not put aside; the reader archives them.

## The resolver
Without X there is no profile to start from, so it looks under the same handle on Bluesky and eight Mastodon instances, for a known kind of mirror, at a site the owner gives, or else at up to five sites Claude (Opus) suggests, each fetched and checked.
- **Strong evidence:** the site the owner gave and accounts it links to; a site or account that names this X account; a verified link to the given site; the same handle together with the full name that Claude gives for it. **Weak:** the same handle alone, a guess, an unofficial mirror. From a page, Mastodon accounts count only with `rel=me`.
- A page counts as naming the X account only if it links to that one and no other. Feeds whose address has `comments`, `jobs`, `careers` or `events` as a part are not suggested.
- An account without a post is not suggested, nor is what is followed or was rejected. Strong evidence first, then the latest post.
- **Only places that work are taken:** a Bluesky or Mastodon account with a post in the last 60 days, a feed with one in the last year. With strong evidence they are followed at once, without asking. Weak evidence waits under "For you to decide". A mirror always waits, and isn't offered while the person is read on X itself.
- What the reader rejected or removed is never suggested again.

### Comparison with the checked table
`check-resolver <folder>` runs the lookup over the owner's table without saving. The results are kept outside the repository. Feeds are found only with Claude or a given site. Known weakness: a feed shared by many teams can count as strong evidence for several handles. **The owner has not judged this yet.**

## Import
Another reader's OPML export can be given on the Sources page and in the setup. On the command line, `import <folder>` also reads `x-handles.csv` (people and channels; those not active in the table are kept on file; a feed known from before learns whose it is) and `rejected-matches.csv`. Repeating it changes nothing.
