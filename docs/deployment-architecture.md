# Deployment architecture

How My feed runs in Azure: which resources there are, what each is for, and how they work together.
Everything here is described in [`infra/main.bicep`](../infra/main.bicep) and put in place by [`.github/workflows/deploy.yml`](../.github/workflows/deploy.yml).
The "Deploy to Azure" button in the [README](../README.md) applies the same template by hand.
The steps to set up either are in [Deployment](../agents/specs/deployment.md).

> **Status: not deployed yet.** The template compiles and the image runs locally, but the whole has not run on Azure.

## Overview

One container image runs as two programs. The **web app** shows the feed and is always running, so that it opens fast. The **collector** wakes up every two hours and goes through everyone's feeds: it reads the sources, lets Claude sort and summarize, and stores the result. They never call each other: they share files in Blob Storage. When someone presses **Build now**, the web app itself does the collector's main work for that person. There is no database server.

Everyone with access has a feed of their own, in their own folder of the storage, and pays for Claude and X with their own keys. They enter those in the app, so no Claude or X key is part of the deployment ([Settings and setup](../agents/specs/settings.md)).

### While it runs

```mermaid
flowchart LR
  reader(["Reader's browser"])
  google["Google sign-in"]
  sources["Feeds, sites,<br/>Bluesky, Mastodon, X"]

  subgraph rg["Azure resource group"]
    subgraph env["Container Apps"]
      auth["Built-in sign-in"]
      web["<b>Web app</b><br/>always running"]
      job["<b>Collector job</b><br/>every 2 hours"]
    end
    blob[("<b>Blob Storage</b><br/>all data")]
  end

  claude["Claude API"]

  reader -->|HTTPS| auth
  google -->|verified email| auth
  auth --> web
  sources --->|new posts| job
  sources -.->|Build now| web
  web <-->|files| blob
  job <-->|files| blob
  web <-->|full summaries,<br/>questions| claude
  job <-->|sorting, grouping,<br/>summaries| claude
```

### What supports it

```mermaid
flowchart LR
  ghcr["GitHub registry"]

  subgraph rg["Azure resource group"]
    env["<b>Container Apps</b><br/>web app and collector job"]
    identity["<b>Managed identity</b><br/>who the programs are"]
    blob[("<b>Blob Storage</b><br/>all data")]
    vault["<b>Key Vault</b><br/>everyone's own keys"]
    logs["<b>Log Analytics</b><br/>output and errors"]
    budget["<b>Budget</b><br/>watches the whole group"]
  end

  mail(["Email at $5 and $10"])

  ghcr -->|image| env
  env -->|run as| identity
  identity -->|may change| blob
  identity -->|may change| vault
  env -->|write to| logs
  budget --> mail
```

## Resource groups

There is **one resource group**. You create it once and give its name to the deployment (`AZURE_RESOURCE_GROUP`). It holds everything the app has in Azure, and nothing else should be in it:

- GitHub may change this group only, not the rest of the subscription.
- Deleting the group removes the app **and all its data**.
- The budget watches this group's costs only.

These parts live outside the group:

| Part | Where | Why |
|---|---|---|
| App registration for GitHub | Microsoft Entra, in the subscription's tenant | Lets the GitHub workflow sign in to Azure without a password |
| Google OAuth client | Google Cloud | Google only signs people in for apps it knows |
| Image, code, deployment values | GitHub | The registry is free of a fixed fee, unlike Azure's |
| Claude and X accounts | Anthropic, X | Everyone brings their own, and is billed there. The Azure budget doesn't include them |

## Resources in the group

`…` stands for a suffix that Azure calculates from the resource group, because these names must be unique worldwide.

| Resource | Name | What it is for | Settings that matter |
|---|---|---|---|
| Container Apps environment | `myfeed` | The place where both programs run | Sends their output to Log Analytics |
| Container app | `myfeed` | The web app | Always 1 copy, 0.25 CPU, 0.5 GB, HTTPS only |
| Sign-in settings | part of the web app | Google sign-in before any request reaches the app | Google only; a sign-in lasts 30 days |
| Container Apps job | `myfeed-collector` | Collecting and everything Claude does ahead of time | `0 */2 * * *` in UTC, 0.5 CPU, 1 GB, at most 90 minutes for everyone's feeds together, no retry |
| Storage account | `myfeed…` | All data: the list of approved people, and a folder for each person with items, stories, pictures and settings | One private container `data`; no shared keys; replaced files are kept for 14 days |
| Key Vault | `myfeed-…` | Everyone's own Claude key and X token | Written, read and deleted only by the managed identity. A removed key is purged at once |
| Managed identity | `myfeed` | Who the two programs are, so they need no passwords for storage or the vault | Two roles, see below |
| Log Analytics workspace | `myfeed` | Output and errors of both programs | Kept 30 days, at most 0.1 GB a day |
| Budget | `myfeed` | Emails when costs pass $5 and $10 in a month | A warning only; it stops nothing |

The app runs in at most one copy because it is made for a few readers, not because two would break it: every write checks that the file is unchanged since it was read.

## How it works

### Someone opens the app
1. The request reaches Container Apps and goes to the web app, which is always running.
2. The built-in sign-in runs beside the app and sees every request first. Whoever isn't signed in goes to Google.
3. The app gets the verified email. It lets in the administrator and approved people and refuses everyone else ([Sign-in](../agents/specs/sign-in.md)).
4. Someone new is led through a short setup: Claude key, sources, topics, X.
5. Pages come from the reader's own files, which are already stored. Claude is called, with the reader's own key, only when a story without a full summary is opened, a question is asked or an edition is built by hand.

### Every two hours
1. The job starts and goes through the administrator and the approved people, one after the other. What fails for one doesn't stop the others.
2. For each, it takes a lease on their feed. If another run holds it, that feed is left to the other run.
3. It reads their sources, and Claude screens what is new, with their key. Once a day, at the hour they chose, Claude also groups and ranks it into the daily edition and writes the short and full summaries.
4. It writes the results to their folder. The web app shows them with the next request.

### Someone presses "Build now"
1. The web app takes the same lease on their feed as the collector would. If a run holds it, the page says so.
2. In the background it reads their sources, screens what is new, and builds an edition and its short summaries.
3. A new version of the web app ends a build that is under way. What it had stored is kept, and the next run goes on from there.

### A new version

```mermaid
flowchart LR
  push["Push to main"] --> test["Run the .NET tests"]
  test --> build["Build one image"]
  build --> registry["Store it in ghcr.io,<br/>tagged with the commit"]
  registry --> login["Sign in to Azure<br/>without a password"]
  login --> bicep["Apply main.bicep to<br/>the resource group"]
  bicep --> done["Web app and collector<br/>use the new image"]
```

The template describes the wanted state, so the first deployment creates everything and later ones change only what is different. If a step fails, the later ones don't run.

## Who may do what

| Who | Signs in with | May |
|---|---|---|
| The two programs | Managed identity `myfeed` | Read and write files (Storage Blob Data Contributor, this storage account) and read, write and delete secrets (Key Vault Secrets Officer, this vault) |
| The GitHub workflow | Federated credential, only for the `production` environment of this repository | Everything in the resource group (Owner, because it assigns the two roles above) |
| The administrator | Google account in `ADMIN_EMAIL` | Use their own feed, and approve and remove others |
| Approved people | Google | Use their own feed |
| Whoever has access to the resource group in Azure | Azure account | Can give themselves the right to read everyone's data and keys. The app itself shows them to nobody else |

## What you supply

The template contains no subscription, address, email or key. Everything comes from the GitHub environment `production`, or from the form that the button opens.

| GitHub name | Type | Bicep parameter | Ends up in |
|---|---|---|---|
| `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | Variable | none | Used by the workflow to sign in to Azure |
| `AZURE_RESOURCE_GROUP` | Variable | none | Where the template is applied |
| `GOOGLE_CLIENT_ID` | Variable | `googleClientId` | Sign-in settings |
| `GOOGLE_CLIENT_SECRET` | Secret | `googleClientSecret` | Secret of the web app |
| `ADMIN_EMAIL` | Secret | `adminEmail` | Setting of both programs |
| `REGISTRY_TOKEN` | Secret, only for a private image | `registryToken` | Secret of the web app and the job, to fetch the image |
| `BUDGET_EMAIL` | Secret | `budgetEmail` | Budget |
| `BUDGET_START` | Variable | `budgetStart` | Budget; first day of the month of the first deployment, never changed later |
| `TIME_ZONE` | Variable, optional | `timeZone` | Setting of both programs, such as `Europe/Berlin` (the default). Decides what 6:00 means, when the daily edition comes out unless someone chooses another hour |

The workflow adds the image and the registry user itself.

## Costs

Every resource is billed by use, and none has a fixed monthly price in this setup. The largest steady part is the web app, because one copy of it always runs. Container Apps includes [180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests a month](https://learn.microsoft.com/en-us/azure/container-apps/billing) for free in each subscription. The web app alone uses more than that: about 660,000 vCPU-seconds and 1.3 million GiB-seconds a month. While it does nothing, Azure charges a lower idle rate, but only when it handles no request, uses less than 0.01 CPU and receives less than 1,000 bytes a second. The collector always pays the full rate. Real costs are unknown until the first month has passed. Claude and X are billed to everyone's own accounts, with limits that each person sets in the app.

## Known gaps

- **Feeds are collected one after the other.** That is fine for a few people. With many, a run could reach its 90 minutes, and the last ones would wait for the next run.
- **Data doesn't move by itself.** A new deployment starts empty. Copying existing data into the storage account still has to be prepared.
- **Sign-in is unproven.** Microsoft doesn't document how Google's verified email arrives. If it differs from what the app expects, the app refuses everyone until it is adjusted.
- **No backup outside the storage account.** Replaced files are kept for 14 days; that doesn't cover logs that are only added to, or the loss of the whole group.
- **The registry token expires**, if the image is private. After that a new copy of the app and the collector can't start until the token is replaced.
