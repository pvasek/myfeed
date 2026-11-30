# Skeleton on the laptop

**Type:** AFK  
**User stories:** 7, 40

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

A solution with the web app, the collector program, core, channels and storage modules, and a React UI served by the web app. The web app stores and reads JSON documents in a local folder. On the laptop it runs without Google. Continuous integration builds everything and runs all tests.

## Acceptance criteria

- [x] Starting the web app in development shows the UI page, and the page shows a document read from the folder store
- [x] The store reads a document with its version tag, creates only if absent, and replaces only if the tag still matches
- [x] An update re-reads and re-applies its change when another writer got there first
- [x] Lines appended to a log are read back in order; repeated record IDs and an incomplete last line are ignored
- [x] Documents can be listed by prefix in name order
- [x] Continuous integration builds the UI and the .NET code and runs both test suites
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

None - can start immediately
