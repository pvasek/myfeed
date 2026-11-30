# Claude spending record and monthly limit

**Type:** AFK  
**User stories:** 40, 41

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

Every call is recorded and a monthly limit is enforced.

## Acceptance criteria

- [x] Each call records step, model, tokens and cost, including Haiku's higher price above 100,000 tokens
- [x] At the limit no call is made, items are kept unscreened, and the page says so
- [x] The page shows this month's cost by step
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 01 (Items screened by Haiku)
