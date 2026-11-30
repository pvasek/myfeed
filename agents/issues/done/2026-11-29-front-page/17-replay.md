# Rebuild editions from stored items

**Type:** AFK  
**User stories:** 44

## Parent

`agents/prds/todo/2026-11-29-front-page.md`

## What to build

A command rebuilds a range of days elsewhere.

## Acceptance criteria

- [x] It prints the expected cost and calls Claude only after confirmation
- [x] It reads stored items only and never touches the real data
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 06 (Edition checks and rule-based fallback)
- Issue 09 (Short Haiku summaries)
