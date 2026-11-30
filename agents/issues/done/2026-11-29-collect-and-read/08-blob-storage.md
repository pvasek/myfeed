# Files on Blob Storage

**Type:** AFK  
**User stories:** 41

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

The storage module works on Blob Storage with the same guarantees as on a folder.

## Acceptance criteria

- [x] The folder and blob implementations pass the same tests, blob against Azurite
- [x] Two writers changing one document both keep their changes
- [x] Versioning is on with a 14-day rule and no hierarchical namespace in the infrastructure code
- [x] The web app and the collector choose the implementation by configuration, with a managed identity in Azure
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 02 (Deployed to Azure behind Google sign-in)
- Issue 04 (One feed collected and listed)
