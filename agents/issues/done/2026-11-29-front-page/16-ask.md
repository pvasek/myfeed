# Ask about a story

**Type:** AFK  
**User stories:** 32, 33

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

Questions are answered from a story's sources.

## Acceptance criteria

- [x] The answer is streamed, based on stored texts, and says when they do not cover the question
- [x] Limited to 20 a day and 1,000 characters, counted towards spending, and not stored
- [x] At the limit the box explains why
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 02 (Claude spending record and monthly limit)
- Issue 10 (Story page)
