# Article text and stored images

**Type:** AFK  
**User stories:** 30, 43

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

Items get their article text and a stored image.

## Acceptance criteria

- [x] Full text is extracted from saved pages; a paywall, refusal or page without an article falls back to the excerpt and says which it is
- [x] Nothing is fetched when the feed carries the full text
- [x] Images are re-encoded to a bounded size and served from storage; other formats and oversized images are refused
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-collect-and-read/05-safe-fetch.md`
