# Deployment architecture

How Your feed runs in Azure: which resources there are, what each is for, and how they work together.
Everything here is described in [`infra/main.bicep`](../infra/main.bicep) and put in place by [`.github/workflows/deploy.yml`](../.github/workflows/deploy.yml).
The steps to set it up are in [Deployment](../agents/specs/deployment.md).

> **Status: not deployed yet.** The template compiles and the image runs locally, but the whole has not run on Azure.

## Overview

One container image runs as two programs. The **web app** shows the feed and sleeps when nobody reads. The **collector** wakes up every two hours, reads the sources, lets Claude sort and summarize, and stores the result. They never call each other: they share files in Blob Storage. There is no database server.

### While it runs

```mermaid
flowchart LR
  reader(["Reader's browser"])
  google["Google sign-in"]
  sources["Feeds, sites,<br/>Bluesky, Mastodon, X"]

  subgraph rg["Azure resource group"]
    subgraph env["Container Apps"]
      auth["Built-in sign-in"]
      web["<b>Web app</b><br/>asleep when unused"]
      job["<b>Collector job</b><br/>every 2 hours"]
    end
    blob[("<b>Blob Storage</b><br/>all data")]
  end

  claude["Claude API"]

  reader -->|HTTPS| auth
  google -->|verified email| auth
  auth --> web
  sources --->|new posts| job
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
    vault["<b>Key Vault</b><br/>Claude key, X token"]
    logs["<b>Log Analytics</b><br/>output and errors"]
    budget["<b>Budget</b><br/>watches the whole group"]
  end

  mail(["Email at $5 and $10"])

  ghcr -->|image| env
  env -->|run as| identity
  identity -->|may change| blob
  identity -->|may read| vault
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
| Claude and X accounts | Anthropic, X | They bill separately, so the Azure budget doesn't include them |

## Resources in the group

`…` stands for a suffix that Azure calculates from the resource group, because these names must be unique worldwide.

| Resource | Name | What it is for | Settings that matter |
|---|---|---|---|
| Container Apps environment | `yourfeed` | The place where both programs run | Sends their output to Log Analytics |
| Container app | `yourfeed` | The web app | 0 to 1 copies, 0.25 CPU, 0.5 GB, HTTPS only |
| Sign-in settings | part of the web app | Google sign-in before any request reaches the app | Google only; a sign-in lasts 30 days |
| Container Apps job | `yourfeed-collector` | Collecting and everything Claude does ahead of time | `0 */2 * * *` in UTC, 0.5 CPU, 1 GB, at most 30 minutes, no retry |
| Storage account | `yourfeed…` | All data: items, stories, pictures, settings, approved people | One private container `data`; no shared keys; replaced files are kept for 14 days |
| Key Vault | `yourfeed-…` | The Claude key and the X token | Read only by the managed identity |
| Managed identity | `yourfeed` | Who the two programs are, so they need no passwords for storage or the vault | Two roles, see below |
| Log Analytics workspace | `yourfeed` | Output and errors of both programs | Kept 30 days, at most 0.1 GB a day |
| Budget | `yourfeed` | Emails when costs pass $5 and $10 in a month | A warning only; it stops nothing |

The app runs in at most one copy because it is made for a few readers, not because two would break it: every write checks that the file is unchanged since it was read.

## How it works

### Someone opens the app
1. The request reaches Container Apps. If the web app is asleep, it is started first, so the first page takes longer.
2. The built-in sign-in runs beside the app and sees every request first. Whoever isn't signed in goes to Google.
3. The app gets the verified email. It lets in the administrator and approved people and refuses everyone else ([Sign-in](../agents/specs/sign-in.md)).
4. Pages come from files that are already stored. Claude is called only when a story is opened for the first time or a question is asked.

### Every two hours
1. The job starts and takes a lease in storage. If another run holds it, this one ends at once.
2. It reads the sources, then Claude screens, groups, ranks and summarizes what is new.
3. It writes the results to storage and ends. The web app shows them with the next request.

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
| The two programs | Managed identity `yourfeed` | Read and write files (Storage Blob Data Contributor, this storage account) and read secrets (Key Vault Secrets User, this vault) |
| The GitHub workflow | Federated credential, only for the `production` environment of this repository | Everything in the resource group (Owner, because it assigns the two roles above) |
| The administrator | Google account in `ADMIN_EMAIL` | Use the app and approve others |
| Approved people | Google | Use the app |

## What you supply

The template contains no subscription, address, email or key. Everything comes from the GitHub environment `production`.

| GitHub name | Type | Bicep parameter | Ends up in |
|---|---|---|---|
| `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | Variable | none | Used by the workflow to sign in to Azure |
| `AZURE_RESOURCE_GROUP` | Variable | none | Where the template is applied |
| `GOOGLE_CLIENT_ID` | Variable | `googleClientId` | Sign-in settings |
| `GOOGLE_CLIENT_SECRET` | Secret | `googleClientSecret` | Secret of the web app |
| `ADMIN_EMAIL` | Secret | `adminEmail` | Setting of the web app |
| `CLAUDE_API_KEY` | Secret | `claudeApiKey` | Key Vault |
| `X_BEARER_TOKEN` | Secret, optional | `xBearerToken` | Key Vault; without it X isn't read |
| `REGISTRY_TOKEN` | Secret | `registryToken` | Secret of the web app and the job, to fetch the image |
| `BUDGET_EMAIL` | Secret | `budgetEmail` | Budget |
| `BUDGET_START` | Variable | `budgetStart` | Budget; first day of the month of the first deployment, never changed later |
| `TIME_ZONE` | Variable, optional | `timeZone` | Setting of both programs, such as `Europe/Berlin` (the default). Decides when the 6:00, 12:00 and 18:00 editions come out |

The workflow adds the image and the registry user itself.

## Costs

Every resource is billed by use, and none has a fixed monthly price in this setup. Container Apps includes [180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests a month](https://learn.microsoft.com/en-us/azure/container-apps/billing) for free in each subscription, and a sleeping app costs nothing. With its size and schedule, the collector alone stays within that as long as a run takes less than about 16 minutes on average. Real costs are unknown until the first month has passed. Claude and X have their own limits, set in the app.

## Known gaps

- **Data doesn't move by itself.** A new deployment starts empty. Copying existing data into the storage account still has to be prepared.
- **Sign-in is unproven.** Microsoft doesn't document how Google's verified email arrives. If it differs from what the app expects, the app refuses everyone until it is adjusted.
- **No backup outside the storage account.** Replaced files are kept for 14 days; that doesn't cover logs that are only added to, or the loss of the whole group.
- **The registry token expires.** After that the app can't start from zero until the token is replaced.
