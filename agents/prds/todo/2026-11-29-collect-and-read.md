# Collect and read

PRD 1 of 4 for **My feed**. Next: front page, people and channels, tuning.

## Problem Statement

I follow many feeds and have no good way to see what is new. My current reader shows everything, and many feeds are dead without my knowing which. Before anything can be ranked or summarised, I need an app of my own that collects reliably, costs almost nothing to host, and that only I can open.

## Solution

A private web app on Azure that I sign in to with Google. A scheduled collector reads my feeds every two hours and stores what is new as files. The app shows a plain list of new items, newest first, and tells me when the last collection ran and which feeds are failing. There is no database server.

This is the first slice of the product. It is plain, but it is deployed, signed in, and fed with real data.

## User Stories

### Access
1. As the owner, I want to sign in with my Google account, so that I don't manage another password.
2. As the owner, I want only the email addresses in a configured list to get in, so that nobody else can read or change my feed.
3. As the owner, I want someone who signs in with another Google account to see a clear "not allowed" page, so that the refusal is unambiguous.
4. As the owner, I want an empty allowlist to refuse everyone, so that a configuration mistake never opens the app.
5. As the owner, I want to stay signed in across days and across the app going to sleep, so that reading starts with one tap.
6. As the owner, I want to sign out, so that I can use the app on a shared device.
7. As the developer, I want to run the app on my laptop without Google, so that I can work on it offline.
8. As the owner, I want the laptop bypass to be impossible in Azure, so that a wrong setting can't remove sign-in.
9. As the owner, I want requests from other websites to be unable to change my data, so that a link I click elsewhere can't do anything here.

### Collecting
10. As the owner, I want my feeds checked every two hours, so that nothing is missed on feeds that list only a few recent posts.
11. As the owner, I want RSS, Atom, RDF and JSON Feed to work, so that any feed I follow can be read.
12. As the owner, I want only new posts stored, so that the list doesn't repeat.
13. As the owner, I want the first read of a feed to bring in only the last seven days, so that an import doesn't flood me with years of posts.
14. As the owner, I want a post that is still listed in a feed months later to never come back as new, so that the start of a month is like any other day.
15. As the owner, I want a post with no date to be handled, so that feeds with poor data still work.
16. As the owner, I want one broken feed to have no effect on the others, so that collecting stays dependable.
17. As the owner, I want unchanged feeds to be skipped cheaply, so that the collector is quick and polite.
18. As the owner, I want a site that asks to be left alone for a while to be left alone, so that my server isn't blocked.
19. As the owner, I want a feed that keeps failing to be checked less often, so that time isn't wasted on it.
20. As the owner, I want two overlapping collector runs to be harmless, so that a slow run never corrupts my data.
21. As the owner, I want a run that crashes halfway to lose nothing and repeat nothing, so that I can trust the list.
22. As the owner, I want the collector to refuse private and internal network addresses, so that a malicious link in a feed can't reach inside my Azure setup.
23. As the owner, I want oversized or endless responses cut off, so that one site can't exhaust the collector.
24. As the owner, I want my name and email never sent to the sites I read, so that collecting stays private.

### Starting data
25. As the owner, I want to import my subscriptions once, so that I start with what I already follow.
26. As the owner, I want running the import twice to change nothing, so that I can repeat it safely.
27. As the owner, I want folders from the export kept as labels, so that the grouping isn't lost.

### Reading
28. As the owner, I want a list of new items grouped by day, so that I can see what came in.
29. As the owner, I want each item to show its title, source and time, so that I can decide what to open.
30. As the owner, I want a title to open the original, so that I can read it at the source.
31. As the owner, I want to see when the last collection ran and how it went, so that I know whether the list is current.
32. As the owner, I want to see which feeds are failing and why, so that I can tell silence from breakage.
33. As the owner, I want the list to work on my phone, so that I can read anywhere.
34. As the owner, I want the page to load from what is already stored, so that a slow source never slows my reading.
35. As the owner, I want text from feeds shown as text, so that no site can run anything in my browser.

### Running it
36. As the developer, I want every Azure resource described in code, so that I can rebuild the environment.
37. As the developer, I want a push to the main branch to build and deploy, so that shipping is routine.
38. As the owner, I want the app to sleep when I'm not reading, so that it costs almost nothing.
39. As the owner, I want an alert if Azure spending passes a small amount, so that a mistake doesn't become a bill.
40. As the developer, I want the same code to run against a folder on my laptop, so that I can look at any stored file directly.
41. As the owner, I want recent earlier copies of my settings and sources kept, so that a bad write can be undone.
42. As the developer, I want to know early which feeds refuse requests from Azure, so that the design can adapt before more is built on it.

## Implementation Decisions

### Shape
- .NET 10. One image with two entry points: the web app, and the collector as a console program that runs to completion. The UI is React and TypeScript, built into the web app and served by it.
- The web app is a Container App that scales from zero to **at most one** replica. The collector is a scheduled Container Apps job, every two hours. Job schedules are evaluated in UTC. The collector has no public address.
- The image lives in GitHub's container registry, which is currently free. A private image needs an access token stored as a registry secret. If the token expires, the app cannot start from zero, so the deployment notes record its expiry date and how to renew it.
- *Changed in December 2026:* the web app no longer sleeps (story 38). One replica always runs, because fast starts matter more than the few dollars a month.
- *Changed in December 2026:* everyone has a feed and keys of their own, entered in the app; see the settings spec.
- Secrets live in Key Vault. The app and the job read them with a managed identity. The Google client secret and the registry token also have to be platform secrets. Microsoft documents Key Vault references for apps but not for jobs, so the job reads Key Vault from code.
- Target for Azure: about $2 a month, with a budget alert at $10.

### Storage module
- A small document store with one interface and two implementations: Blob Storage, and a local folder. Operations: read a document with its version tag, write only if the tag still matches, create only if absent, append a line to a log, list by prefix in name order, and hold a named lease.
- Every read-modify-write goes through a single "update" operation that takes a change function, and re-reads and re-applies it when the tag no longer matches. **Nothing writes a document unconditionally.** Each document has one owning process, but that alone is not enough: two devices can call the web app at the same moment.
- Logs are append-only, and every record has an ID. Readers drop repeated IDs and ignore an incomplete last line.
- Blob versioning is on, with previous versions deleted after 14 days. Versioning does not cover appends, so logs rely on being append-only. The account must not use a hierarchical namespace, which versioning doesn't support.
- Documents in this PRD: channels, channel health, one seen list per channel, one item log per day, and a summary of the latest run.

### Safe fetch module
- The only way any part of the app makes a request to a source. HTTP and HTTPS only.
- Addresses are checked after name resolution, at connection time, and again on each of at most five redirects. Loopback, private, link-local, carrier-grade, multicast and unspecified ranges are refused, including IPv4 addresses written as IPv6.
- Limits: 10 seconds to connect, 30 seconds in total, 5 MB after decompression. At most eight requests in parallel, and one at a time per host.
- Sends stored validators so unchanged feeds answer "not modified". Honours Retry-After. Uses a generic client name with no personal details.

### Feed reader module
- The first implementation of the channel reader interface: given a channel and where it stopped, return new items and the next stopping point. Later channel types implement the same interface.
- Reads RSS 2.0, RSS 1.0 (RDF), Atom and JSON Feed. Document type definitions and external entities are disabled.
- An item's ID is derived from its channel and the feed's own identifier, falling back to the link. Titles and excerpts become plain text, relative links become absolute, and links that aren't HTTP or HTTPS are dropped.
- An item with no usable date takes the time it was first seen.

### Collector module
- A run first takes the collector lease. If it can't, it exits without doing anything. The lease is renewed during the run, and the run stops if it is lost. Microsoft's documentation doesn't say whether scheduled executions can overlap, so this must not depend on the platform.
- The seen list is kept **per channel**. An ID stays in it for as long as the feed still lists the entry, and for 90 days after that. A list by month would forget everything on the first of the month: the imported feeds currently list about 6,000 old entries.
- The first fetch of a channel stores only items published in the last seven days and marks everything else as seen, including entries with no date.
- Items are appended before the seen list is written. A crash in between causes repeats in the log, which readers drop by ID.
- Health per channel: last attempt, last success, last new item, failures in a row, last error in plain words. After five failures in a row, the channel is tried once a day.

### Import
- A one-time command in the collector program reads the subscriptions file from the seed folder and adds channels. A channel is recognised by its normalised address, so repeating the import adds nothing.
- The seed folder is outside the repository, at `~/myfeed-seed`. Its contents must not be committed.

### Sign-in module
- Container Apps built-in authentication with Google sits in front of the web app and requires sign-in for every request. Microsoft states that external requests aren't allowed to set the identity headers.
- The app reads the identity, takes the verified email, and compares it without regard to case against the configured allowlist. Anything missing or malformed is refused. The platform has no per-email restriction for Google, so this check is the app's own. (Changed on 2026-12-23: the setting names one administrator, who approves everyone else inside the app. See the sign-in spec.)
- Microsoft's page doesn't say which header carries the email. The first deployment has to confirm it before the check is written against it.
- The laptop bypass works only in the development environment, and the app refuses to start if it is enabled while running in Azure.
- Requests that change data must be same-origin. Responses carry a strict content security policy.

### Item list page
- Items of the last seven days, grouped by day in the configured time zone, with the status of the last run and the failing channels. Uses the colours, type and spacing of the approved design.

## Testing Decisions

- Good tests here check what the module does from outside: given these stored files and these responses, these items come out and this is what is stored afterwards. They don't check which internal methods ran.
- **Tested:** storage, safe fetch, feed reader, collector, import.
  - Storage: one set of tests that runs against both implementations, including two writers changing the same document, an interrupted append, and a lost lease. The blob implementation is tested against the Azurite emulator. Azurite is needed only for tests.
  - Safe fetch: a local test server for redirects to private addresses, slow bodies, compressed bodies that expand past the limit, and "not modified".
  - Feed reader: saved real responses in each format, plus damaged ones.
  - Collector: first fetch, repeat fetch, month change, crash between the two writes, overlapping runs, one failing channel among many. The clock is injected.
- **Not tested automatically**, as decided with the owner: sign-in and the item list page. Their issues carry a manual checklist instead, and the sign-in checklist must include a second Google account being refused.
- There is no prior art in the repository, which is empty. These tests set the pattern.

## Out of Scope

- Ranking, screening, grouping, summaries, and any call to Claude (PRD 2).
- Sources other than feeds, and adding or editing sources in the app (PRD 3).
- Boost, Mute, archiving and recheck (PRD 4).
- X. The official API isn't used anywhere in the product.
- Newsletters by email, more than one user, and a native phone app.

## Further Notes

**Glossary, used in all four PRDs**
- **Person:** someone or some organisation I follow, usually known by an X handle.
- **Channel:** one place a person can be read: a feed, a Bluesky account, a watched site. A channel can also stand alone.
- **Item:** one post or article from a channel.
- **Story:** a group of items about the same thing.
- **Edition:** one build of the front page.
- **Digest:** a newsletter feed whose issues quote many people.
- **Left out:** an item that screening decided against. It's kept, with the reason.
- **Not covered:** a person with no active channel.
- **Collector / web app:** the two programs.


**Risk:** many sites treat cloud servers worse than home connections, and several wanted feeds are on Substack. The comparison between a laptop run and an Azure run belongs early, before later PRDs build on it.

**References:** the approved UI design and the architecture page are kept outside the repository. Where they differ from the PRDs, the PRDs win.
