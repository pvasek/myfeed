# Health groups, archive and restore

**Type:** AFK  
**User stories:** 21-24, 28

## Parent

`agents/prds/done/2026-11-29-tuning.md`

## What to build

Dead sources can be cleared.

## Acceptance criteria

- [x] Channels are grouped by health from their history, and unusual silence is flagged
- [x] All silent and broken ones are archived in one step; Undo restores exactly those
- [x] Archived channels are not read and can be restored
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- `../2026-11-29-collect-and-read/11-channel-health.md`
- `../2026-11-29-people-and-channels/01-sources-page.md`
