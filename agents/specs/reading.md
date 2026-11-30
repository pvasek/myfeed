# Reading

Pages are put together from edition files and the reader's state. Reading a page changes nothing; the browser reports visits and changes separately.

## Since the last visit
- The front page shows the editions after the **boundary**, at most 14 days back (7 on the first visit). Each story appears once, in its newest version.
- Order: what needs action, then the first stories of every edition, then the second ones, and so on; newer before older.
- The boundary moves when the reader presses Mark read (to the newest edition on the page), or when a new visit starts after more than four hours without activity (to the newest edition that had been shown). Reporting a visit, opening a story, saving and keeping are activity; looking at a past day is not. It never moves back, and never past an edition that exists.
- Undo restores the boundary from before Mark read.
- A story is **updated** when the reader has seen it before and it gained something since. Those sources are marked new on its page. A story that grew before it was ever seen is simply new.
- The tile opened last is marked and scrolled into view. This lives in the browser tab only.

## Pages
- **Front:** lead with two tiles under it, two side tiles, grid, Left out, Mark read. Pictures are fixed strips from our own storage and never grow. Header of one line, with a bar at the bottom on a phone.
- **Story** (`/story/<id>`): summary, numbered sources, Save, Ask. Every tile opens it. With a single source, the tile's outlet and a button on the page lead straight to the original.
- **Day** (`/day/<date>`): the day's stories and everything collected, with a link to the story an item became part of. The menu lists seven days and a calendar.
- **Saved** (`/saved`): newest first, kept for good. **Everything collected** (`/items`): the plain list.
- Unknown pages, stories and days, empty pages, failed loads and failed changes explain themselves.

## Ask
A question of 1 to 1,000 characters is answered from the story's stored texts (at most 200,000 characters), streamed line by line as JSON. At most 20 a day in the owner's time zone. It counts towards spending, also when the reader walks away. Neither question nor answer is stored. An answer without its last line is not complete, and the page says so.

## State and events
Boundary, saved stories and kept items are one document, changed only with guarded updates, so two devices can't overwrite each other. Opening, saving, unsaving, keeping and asking are recorded in a monthly log.
