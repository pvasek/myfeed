# Since the last visit

**Type:** AFK  
**User stories:** 13, 14, 16-18, 20

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

The front page merges everything since the last visit.

## Acceptance criteria

- [x] Editions after the boundary are merged, newest version of each story, no repeats
- [x] Returning from a story, reloading or viewing a past day keeps the same stories
- [x] Mark read moves the boundary to the newest edition on the page, and Undo restores it
- [x] A visit more than four hours after the last activity starts from the newest edition shown before
- [x] Two devices cannot overwrite each other, and an empty page explains itself
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-collect-and-read/03-email-allowlist.md`
- `../2026-11-29-collect-and-read/08-blob-storage.md`
- Issue 08 (Front page in the approved design)
