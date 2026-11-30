# Channel health, backoff and run status

**Type:** AFK  
**User stories:** 16, 19, 31, 32

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

Health is recorded per channel and shown on the page with the status of the last run.

## Acceptance criteria

- [x] A failing channel does not affect others; its last attempt, success, new item, failures in a row and plain error are recorded
- [x] After five failures in a row a channel is tried once a day, and a success restores the normal pace
- [x] The page shows when the last run finished, how it went, and the failing channels with their reason
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 05 (Safe fetch)
