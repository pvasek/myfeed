# Reading

Pages are put together from edition files and the reader's state. Reading a page changes nothing; the browser reports visits and changes separately.

## Since the last visit
- The front page shows the editions after the **boundary**, at most 14 days back (7 on the first visit). Each story appears once, in its newest version.
- Order: what needs action, then the first stories of every edition, then the second ones, and so on; newer before older.
- The boundary moves when the reader presses Mark read (to the newest edition on the page), or when a new visit starts after more than four hours without activity (to the newest edition that had been shown). Reporting a visit, opening a story, saving and keeping are activity; looking at a past day is not. It never moves back, and never past an edition that exists.
- Left out lists what the same editions left out, each item once with the latest reason, and without those that became part of a story since. It is there also when there are no stories.
- Undo restores the boundary from before Mark read.
- A story is **updated** when the reader has seen it before and it gained something since. Those sources are marked new on its page. A story that grew before it was ever seen is simply new.
- A story is **read** once its page or, from its tile, the original was opened. When the front page is loaded it leaves out what was read; that is among the **read items**. A story read after that stays in place, quieter and marked Read, until the page is loaded again, so coming back from a story changes nothing. Mark read, its Undo and a finished build load it again too. On past days and among the saved, read stories stay, quieter and marked Read. The state keeps the version that was seen, for 90 days, so a story that gains something is unread again. Mark read and Save do not make a story read.
- An **item** is read once its original was opened from any list, a story's sources or a number in its summary, or once its story was read in a version that had it. Items that a story gains later are unread, except those that only repeat a source. It is shown quieter and marked Read under "Everything of this day", in Left out and in Everything collected. When the last source of a story is read this way, so is the story. Opened originals are remembered for 90 days.
- On the page of a story only the originals that were opened are marked, because the story itself is read by being there.
- The tile opened last is marked and scrolled into view. This lives in the browser tab only.

## Pages
- **Front:** lead with two tiles under it, two side tiles, grid, Left out, Mark read. The line at the end says when the running version was released (built). Pictures are fixed strips from our own storage, always above the headline, also on a phone, and never grow. Header of one line with the icon, which leads here, the date menu and the account button ([sign-in](sign-in.md)), and a bar at the bottom on a phone.
- **Story** (`/story/<id>`): short summary, full summary, numbered sources, Ask. Save is above the headline, at the right end of the line with the labels, because it is about the whole story. Every tile opens it. With a single source, the tile's outlet and a button on the page lead straight to the original. Back leads to the list the story was opened from (since the last visit, a day, saved, or read items), which the date menu keeps showing, and where the story is marked and scrolled to. It stays at the top while scrolling.
- **Day** (`/day/<date>`): the day's stories and everything collected, with a link to the story an item became part of. The menu lists seven days and a calendar.
- **Read items** (`/read`): the stories that were read, the last one first, for 90 days. They come 24 at a time, the next ones when the end of the list comes near; Show more does the same by hand, also after a failure. A story that has gained something since is back on the front page instead. When every story on the front page was read, it says so and still shows Left out. Mark read is offered only while a story on the page is unread; without it, the boundary moves with the next visit.
- **Saved** (`/saved`): newest first, kept for good. **Everything collected** (`/items`): the plain list.
- While a page waits for the server, it shows a spinner and says that it is loading.
- Unknown pages, stories and days, empty pages, failed loads and failed changes explain themselves.

## Full summary
Written by Sonnet from the sources' whole texts (at most 80,000 characters, shared equally) ahead of time, right after an edition is built, and kept. It brings its own short version, which takes the place of the edition's. One that is missing is written when the story is opened: the short summary is on the page at once, with a visible sign that the full one is being written, and it appears by itself when it is ready.
- **Ahead of time:** for the stories of the editions of the last 24 hours, the newest edition first and in the order of its page. What failed is tried again in the next run. Each day of the month (UTC) frees an equal part of the spending limit; while the month's total is above what is freed so far, nothing is written ahead, so that enough is left for screening, editions and Ask. Those stories, and older ones without a full summary, get it when they are opened.
- **When:** only for stories whose sources have at least 1,500 characters together. A story that has gained a source gets a new one with that edition; until then the old one is shown, and the page says so. Several openings at once share one call. Opening a story just while a run writes it can pay for it twice. A reader who leaves finds it later.
- **In short:** written by the same model in the same answer, after everything else, so it is chosen from all the sources and all the details below it. One or two sentences, about 30 words, without source numbers. If it is empty, the short summary of the edition stays.
- **Parts:** sections (the first is "What happened"; with paragraphs, points or code), a picture of two to six boxes, key numbers, what it means for this reader (told the boosted topics and what was learned) and what is uncertain. Empty parts are left out.
- **Checks:** a key number is shown only when its figures are in a source. Numbers in brackets lead to the numbered sources; those of sources that don't exist are removed, and with a single source all are. Everything is shown as text.
- A failure is explained and can be tried again. The spending limit applies.

## Ask
A question of 1 to 1,000 characters is answered from the story's stored texts (at most 200,000 characters), streamed line by line as JSON. At most 20 a day in the owner's time zone. It counts towards spending, also when the reader walks away. Neither question nor answer is stored. An answer without its last line is not complete, and the page says so.

## State and events
Boundary, read stories, saved stories and kept items are one document, changed only with guarded updates, so two devices can't overwrite each other. Opening, saving, unsaving, keeping and asking are recorded in a monthly log.
