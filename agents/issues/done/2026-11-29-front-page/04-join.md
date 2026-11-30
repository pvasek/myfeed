# Duplicates joined and posts attached to articles

**Type:** AFK  
**User stories:** 3

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

Items about the same link become one entry.

## Acceptance criteria

- [x] Links are normalised: tracking parameters, fragment, scheme, trailing slash
- [x] Same link, or same title on the same site, is one entry with several appearances
- [x] A post attaches to the article it links to, also one collected up to 60 days earlier
- [x] Similar but different titles stay apart
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-collect-and-read/07-seen-list.md`
