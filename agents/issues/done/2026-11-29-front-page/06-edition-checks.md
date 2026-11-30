# Edition checks and rule-based fallback

**Type:** AFK  
**User stories:** 38, 39

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

Whatever the model answers, an edition is complete.

## Acceptance criteria

- [x] Every kept item is in exactly one story: omitted, duplicated and unknown items are handled
- [x] Existing stories are never split or merged
- [x] After two unusable answers, or at the spending limit, the edition is built by rule: coverage, Boost, age
- [x] Repeated or interrupted runs for a slot give one edition
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 02 (Claude spending record and monthly limit)
- Issue 05 (First edition)
