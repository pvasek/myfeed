# Deployed to Azure behind Google sign-in

**Type:** HITL  
**User stories:** 1, 36-39

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

Every Azure resource is described in code and a push to the main branch builds one image and deploys the web app and the collector job. Google sign-in is required for every request. Needs the owner: an Azure subscription, a Google OAuth client, a registry token and the Claude key.

## Acceptance criteria

- [x] The infrastructure code compiles and describes the container environment, web app (zero to one replica), scheduled job, storage, Key Vault, identity, logs and a budget alert at $10
- [x] One image starts as either the web app or the collector, and the image builds and runs locally
- [x] The deployment workflow builds, pushes to GitHub's registry and deploys
- [x] Deployment notes list every manual step, the registry token's expiry and how to renew it
- [ ] (Owner) The app is deployed to the chosen subscription, and an anonymous visitor is sent to Google
- [ ] (Owner) It is recorded which identity header carries the email
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 01 (Skeleton on the laptop)
