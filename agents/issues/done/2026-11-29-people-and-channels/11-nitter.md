# Nitter, off by default

**Type:** AFK  
**User stories:** 32-36

## Parent

`agents/prds/todo/2026-11-29-people-and-channels.md`

## What to build

Nitter can be switched on for people with no other active channel.

## Acceptance criteria

- [x] Off means no request at all, and the switch explains the risks
- [x] At most twice a day and one request per second, with a failing instance skipped for 24 hours
- [x] A bot check instead of a feed counts as a failure, and nothing else is affected
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-front-page/04-join.md`
- Issue 02 (People, handle table import and Not covered)
