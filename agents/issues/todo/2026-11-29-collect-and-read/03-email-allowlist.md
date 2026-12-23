# Email allowlist

**Type:** HITL  
**User stories:** 2-6, 8, 9

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

Only addresses on the configured allowlist get in. Others see a "not allowed" page. Sign-out works, changes need a same-origin request, and the laptop bypass cannot run in Azure.

## Acceptance criteria

- [x] An allowed address gets in regardless of case; any other, a missing, unverified or malformed identity gets 403
- [x] An empty allowlist refuses everyone
- [x] (Added 2026-12-23) The setting names one administrator, who approves and removes other addresses on a page only they can use; a removed person is refused at once
- [x] The app refuses to start with the bypass enabled in Azure or outside development
- [x] A request that changes data from another origin is refused
- [x] Pages carry a strict content security policy, and the page offers sign-out
- [ ] (Owner) A second Google account is refused on the deployed app, and sign-in survives the app going to sleep
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 02 (Deployed to Azure behind Google sign-in)
