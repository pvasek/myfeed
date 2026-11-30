# All feed formats and poor data

**Type:** AFK  
**User stories:** 11, 15, 35

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

RSS 2.0, RSS 1.0, Atom and JSON Feed are read, including feeds with missing or odd data.

## Acceptance criteria

- [x] Each format yields items with ID, title, link, excerpt and date
- [x] Document type definitions and external entities are never processed
- [x] A missing identifier falls back to the link, relative links become absolute, an undated item gets the time it was first seen
- [x] Dates in common broken formats are read; a damaged feed fails with a plain message
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 04 (One feed collected and listed)
