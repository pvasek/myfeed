# First fetch, seen list and crash safety

**Type:** AFK  
**User stories:** 12-14, 21

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

Each channel has its own seen list, so nothing comes back and nothing floods in.

## Acceptance criteria

- [x] The first fetch stores only the last seven days and marks the rest, and undated entries, as seen
- [x] An entry still listed months later, across a month change, does not come back
- [x] An entry absent from the feed is forgotten after 90 days
- [x] A crash between storing items and the seen list loses nothing, and readers show nothing twice
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 04 (One feed collected and listed)
