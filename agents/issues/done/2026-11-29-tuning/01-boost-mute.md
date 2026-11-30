# Boost and Mute

**Type:** AFK  
**User stories:** 1-3, 17

## Parent

`agents/prds/done/2026-11-29-tuning.md`

## What to build

People and channels can be boosted and muted.

## Acceptance criteria

- [x] Channel setting wins over person setting
- [x] Muted items go to Left out with the reason "muted", whatever the model says
- [x] Explicit settings win over anything learned
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-front-page/06-edition-checks.md`
- `../2026-11-29-people-and-channels/02-people-import.md`
