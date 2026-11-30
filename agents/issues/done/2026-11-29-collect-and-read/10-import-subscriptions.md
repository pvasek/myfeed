# Import subscriptions

**Type:** AFK  
**User stories:** 25-27

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

A one-time command imports the subscriptions file from a given folder.

## Acceptance criteria

- [x] Every distinct feed becomes a channel with its title and folder labels
- [x] Repeating the import, or importing the same address written differently, adds nothing
- [x] Nothing from the seed folder is stored in the repository
- [x] The owner's real file imports without errors on the laptop
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 05 (Safe fetch)
- Issue 07 (First fetch, seen list and crash safety)
