# Items screened by Haiku

**Type:** AFK  
**User stories:** 35, 36, 38, 42

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

New items are screened one at a time and shown as kept or left out with a reason.

## Acceptance criteria

- [x] Verdict, reason, topics, kind and needs-action are stored in a verdict log; the latest wins
- [x] An item missing from an answer is asked about once more, then kept as "not screened"
- [x] Unknown IDs, refused, cut-off, malformed and failed answers lose no item
- [x] Text in an article cannot affect any other item
- [x] No test calls the real API
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-collect-and-read/07-seen-list.md`
