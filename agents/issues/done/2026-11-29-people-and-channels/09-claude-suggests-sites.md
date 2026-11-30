# Claude suggests likely sites

**Type:** AFK  
**User stories:** 12, 13

## Parent

`agents/prds/todo/2026-11-29-people-and-channels.md`

## What to build

Opus suggests up to five sites or feeds for a handle.

## Acceptance criteria

- [x] Each is fetched and checked before it is shown; one that cannot be read is dropped
- [x] Found sites are searched for feeds and account links
- [x] A refusal or the spending limit leaves the direct lookups working
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-front-page/02-spending-limit.md`
- Issue 08 (Find one handle elsewhere)
