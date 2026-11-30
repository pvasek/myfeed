# Collector every two hours, one run at a time

**Type:** AFK  
**User stories:** 10, 20

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

The collector runs on a schedule, and overlapping runs are harmless.

## Acceptance criteria

- [x] A run that cannot take the lease exits without changing anything
- [x] The lease is renewed during a run, and a run that loses it stops writing
- [x] A lease left by a crashed run expires
- [x] The infrastructure code schedules the job every two hours with a timeout
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 07 (First fetch, seen list and crash safety)
- Issue 08 (Files on Blob Storage)
