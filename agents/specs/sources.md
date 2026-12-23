# Sources

## People and channels
- A **person** has a name and an optional X handle. A **channel** is one place to read, belongs to a person or to nobody, and is active, dormant (on file, not read), archived or removed. Removed channels stay known, so items keep their source's name; adding one again brings nothing old.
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

- **X** (needs `X:BearerToken` and people listed in the settings): the official API, with an app-only token, for exactly the listed people, whether or not they are covered elsewhere. Like Nitter channels, these aren't stored. Reposts and replies, also to oneself, are not asked for. Pictures come only from link cards.
  - Every post returned costs $0.005 and every account looked up $0.01, once. A read asks for what is new since the last good one: a day back the first time, at most three days later on, the newest first.
  - Limits: dollars a month (20 unless changed) and posts of one person a day (10; at least 5, as X returns no fewer). A read that could pass either isn't made. What was paid for is logged by month (UTC). The limit is the app's own count; the hard limit is set at X.
  - A refused token, missing credit or too many requests stop reading X for that run. An account that isn't there is looked for again after 30 days.
  - Listed people count as covered and aren't read through Nitter. Taking someone off the list keeps their items and their name.

## What arrives in editions
- The same words by one person on two networks within 24 hours are one entry (at least 30 characters, links and punctuation aside, one may be cut short).
- **Coverage** counts people; a channel of nobody counts for itself.
- **Digests:** links in an issue are stored by link key, and people by their X handle. Each issue of the last seven days that points to a page adds one to its coverage for grouping, and moves its story up three places on the front page, also when the digest comes after the story. A mention creates no item.
- A post's article text is its own words, followed by the text of the page it points to.

## Adding
- A site or feed address is read; the feeds it names, or else the usual places, are shown with their latest posts. A Bluesky or Mastodon account is given by address or link. A site without a feed is shown with the links that count as posts. What can't be read is explained.
- X handles are accepted plain, with an at sign, or as links. One is looked up at once; several wait in a queue, and each run looks up 20. A handle leaves the queue only after its suggestions are stored.

## The resolver
Without X there is no profile to start from, so it looks under the same handle on Bluesky and eight Mastodon instances, for a known kind of mirror, at a site the owner gives, or else at up to five sites Claude (Opus) suggests, each fetched and checked.
- **Strong evidence:** the site the owner gave and accounts it links to; a site or account that names this X account; a verified link to the given site. **Weak:** the same handle, a guess, an unofficial mirror. From a page, Mastodon accounts count only with `rel=me`.
- A page counts as naming the X account only if it links to that one and no other. Feeds whose address has `comments`, `jobs`, `careers` or `events` as a part are not suggested.
- An account without a post is not suggested, nor is what is followed or was rejected. Strong evidence first, then the latest post.
- **Nothing is subscribed without the owner's confirmation.** A confirmed channel without a post in 30 days is kept on file. A rejected match is never suggested again.

### Comparison with the checked table
`check-resolver <folder>` runs the lookup over the owner's table without saving. The results are kept outside the repository. Feeds are found only with Claude or a given site. Known weakness: a feed shared by many teams can count as strong evidence for several handles. **The owner has not judged this yet.**

## Import
`import <folder>` also reads `x-handles.csv` (people and channels; those not active in the table are kept on file; a feed known from before learns whose it is) and `rejected-matches.csv`. Repeating it changes nothing.
