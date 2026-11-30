# One feed collected and listed

**Type:** AFK  
**User stories:** 11, 12, 28-30, 34, 35

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

A collector run reads the configured feeds, stores new items and the page lists them by day with title, source and time, linking to the original.

## Acceptance criteria

- [x] A run over an RSS feed and an Atom feed stores their items; a second run adds nothing
- [x] The item list shows the last seven days grouped by day, newest first
- [x] Titles and excerpts are plain text, and only HTTP and HTTPS links are kept
- [x] The list is served from storage alone
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 01 (Skeleton on the laptop)
