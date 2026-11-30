# Compare feeds read from the laptop and from Azure

**Type:** HITL  
**User stories:** 42

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

A command reports how each channel answers, and compares two such reports.

## Acceptance criteria

- [x] The report lists channel, outcome and reason, and the comparison lists channels that differ
- [ ] (Owner) A report from Azure is compared with one from the laptop, and the differences are written into the spec with a decision
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 09 (Collector every two hours, one run at a time)
- Issue 10 (Import subscriptions)
- Issue 11 (Channel health, backoff and run status)
