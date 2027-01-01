# Editing

## Screening
Runs in the collector after collecting, over items of the last three days without a verdict.
- **Each item is asked about alone**, so the text of one can't influence the verdict on another. (The PRD allowed groups of up to 20. Alone costs well under a dollar a month with Haiku.)
- A verdict is keep or leave out, a reason of at most 140 characters, topics from the owner's list, a kind (article, release, podcast, post, advisory), and whether it needs action.
- Verdicts are an append-only log; the latest on an item wins.
- There is no number of items to reach. In doubt an item is kept, because the edition looks at everything together and drops more.
- **Fails open:** without a usable answer an item is asked about once more and then kept as "Not screened". At the spending limit it is kept without asking.

## Article text
For every kept item, once, after screening.
- When the feed carries the text (at least 1,500 characters), nothing is fetched. Otherwise the item's page is fetched through safe fetch and its article extracted.
- A refusal, a page that isn't HTML, a page without a readable article of at least 600 characters, and a page that declares itself not free fall back to the excerpt. The article records which it is. Text is at most 50,000 characters.
- The picture is the entry's own, or else the page's preview image. JPEG, PNG, WebP and GIF of at least 60 pixels a side and at most 40 megapixels (checked before decoding) are re-encoded as JPEG of at most 800 by 1,200, and stored by content. Pictures are served only from storage.

## Joining
Pure and without a model, over kept items.
- Same page: equal links after dropping scheme, `www`, default port, fragment, trailing slash and tracking parameters, and sorting the rest.
- Same title on the same site within three days, for titles of at least 15 characters.
- A post attaches to the article it links to. The lead of an entry is an article rather than a post, and the earliest.
- Links are remembered for 60 days, so a later item knows the earlier one about the same page. Similar but different titles stay apart.

## Editions
- **One edition a day.** Grouping and the full summaries cost the most, and what is about the same thing should be seen together. A collector run builds the edition once its hour has passed (06:00 in the configured time zone; everyone can choose another), there is none from that time or later, and at least one kept item of the last 14 days is waiting. Its name is that time in UTC. Sources are still read, and items screened, every two hours. After a change of the hour nothing is built for the past.
- **Build now** makes an edition at once, whatever the hour and also when the day has one already. Its name is the current minute. It holds what is waiting; without anything waiting there is none. After the hour it counts as the day's edition; before it, the regular one still comes.
- Waiting entries are joined, then Sonnet puts each into a running story (in an edition of the last 72 hours) or a new one, and orders the stories. At most 150 entries are shown to it, widest coverage and newest first.
- A story is what belongs in one article: the same event, release or idea with all its sides, such as the announcement, how it works, problems and opinions. Sharing only a field or a company is not enough.
- **Worth reading:** there is no number of stories to reach, and an edition can have none. Sonnet says what a new story is worth to the reader, on its own: high, medium or low. Low goes to Left out, with the reason.
- **Updates:** Sonnet compares new entries with the summary and the last ten posts of the running story, and says whether they change what a reader of it knows. When they don't, they go to Left out and the story stays exactly as it was: not updated, not unread again, no new summary. An entry about a page that a story already has is no news unless Sonnet says so, also when the story is older than 72 hours.
- Both spare what was kept by hand, and what needs action unless the story already says so.
- **Unread stories:** the more stories the front page would still show as unread, the fewer new ones are added: the length ([Tuning](tuning.md)) less the unread ones, but at least a fifth of the length. Once a whole page is unread, only stories of high interest come in. What would have fitted otherwise is **held**: it is in Left out once, competes again in every edition for seven days from then, together with what is new about it, and after that is forgotten. When something new about it comes later, it starts afresh.
- **Checked by code:** unknown and repeated items are dropped, an unknown story number means a new story, a running story appears once, running stories are never merged or split, texts are shortened, an empty title is replaced. An entry about the same page as an earlier item goes to that item's story, and never makes another one. Other entries the model left out become stories of medium interest at the end.
- After two unusable answers, or at the spending limit, the edition is built by rule: coverage by different channels, then newest. Nobody has judged the interest then, so nothing is dropped for it.
- The same article (same page and title) from several feeds is one source and counts once. When it comes again later from another feed, it is placed with its story and is no news.
- Stories that need action come first; otherwise the order stays.
- An edition holds everything its tiles show, and what was left out since the one before, with reason and category. An item the reader kept comes back into the next edition.
- An edition without stories is stored too. It says what was left out, and the day isn't asked about again. To the reader who asked for it, there is nothing new.
- **Crash safety:** the whole edition is stored as a draft first. Then stories, the edition (create-only), placed items and links are written, and the draft is marked applied. A run that died is finished by the next one without asking again.

## Short summaries
These are shown until a story has its full summary, which brings its own short version, and for stories too short for one. After an edition, Haiku writes one or two sentences, about 30 words, for every story of the last seven days that has none or has gained a source, from the sources' texts (at most 75,000 characters, shared equally). At most two sentences are kept. It records whether only excerpts were available. After a failure the old summary stays, or there is none, and the next run tries again.

## Replay
`replay <from> <to> <folder>` rebuilds screening, editions and summaries of at most a month from stored items into an empty folder, day by day. It prints the expected cost and asks nothing without "yes". Every edition counts as read, so unread stories hold nothing back. Real data is untouched, except that what it costs counts towards the month.
