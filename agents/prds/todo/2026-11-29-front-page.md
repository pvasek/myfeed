# Front page

PRD 2 of 4 for **Your feed**. Builds on "Collect and read", which also holds the glossary.

## Problem Statement

A list of everything new is still a list I have to work through. I read daily, sometimes after two or three days, and I want to see what matters first. When several sources cover the same thing, that is usually a sign it matters, but a list shows it as separate entries.

## Solution

A newspaper-style front page. Claude leaves out what isn't worth my time, groups items about the same thing into stories, and orders them. Each tile shows a title and a subtitle. Opening one shows a short summary, the numbered sources, and a box to ask a question. The page covers everything since my last visit, and past days are one menu away. Nothing is thrown away: what was left out is one click away, with the reason.

## User Stories

### Front page
1. As a reader, I want the most important story first, so that a short visit is enough.
2. As a reader, I want tiles with a title and subtitle only, so that I can scan quickly.
3. As a reader, I want items about the same thing shown as one story with a count of posts, so that I see what is widely discussed.
4. As a reader, I want small cropped images that never change size, so that text stays visible and nothing distracts me.
5. As a reader, I want tiles without an image to look intentional, so that the page stays even.
6. As a reader, I want a header of one or two lines, so that stories start at the top.
7. As a reader, I want few separator lines, so that the page is calm.
8. As a reader, I want security advisories and breaking changes that need action at the top, so that I don't miss them.
9. As a reader, I want a story that is still developing to be marked, so that I know more is coming.
10. As a reader, I want the page to look right on my phone, so that I can read there.
11. As a reader, I want light and dark, so that it suits the time of day.
12. As a reader, I want the page to be ready when I open it, so that I never wait for a model.

### Since the last visit
13. As a reader, I want everything since my last visit merged into one page, so that a missed day needs no extra steps.
14. As a reader, I want to return from a story to the same page with the same stories, so that I don't lose my place.
15. As a reader, I want the tile I opened last to be highlighted when I return, so that I know where I was.
16. As a reader, I want a "Mark read" button with Undo, so that I decide when I'm done.
17. As a reader, I want a new visit hours later to start from where I left off even if I forgot to press it, so that old stories don't pile up.
18. As a reader, I want phone and desktop to agree on what I've seen, so that I can switch between them.
19. As a reader, I want a story I've seen to come back, marked as updated, when it gains a source, so that I can follow it.
20. As a reader, I want a clear message when there is nothing new, so that I know it isn't broken.

### Past days
21. As a reader, I want a date menu in the header, so that I can look at a day I missed.
22. As a reader, I want to pick any older day from a calendar, so that I can go back further than a week.
23. As a reader, I want looking at a past day to leave my last visit unchanged, so that browsing back is safe.
24. As a reader, I want a past item that became part of a story to link to it, so that I can follow it forward.

### Story page
25. As a reader, I want each story on its own page with its own address, so that I can bookmark it.
26. As a reader, I want a short summary of three to five sentences, so that I know what happened without opening the sources.
27. As a reader, I want the summary written in advance, so that the page opens at once.
28. As a reader, I want numbered sources with outlet, date and title, so that I can read the originals.
29. As a reader, I want sources added since my last visit marked as new, so that I can see what changed.
30. As a reader, I want to be told when only an excerpt was available, so that I know how much the summary rests on.
31. As a reader, I want a story with one source to lead straight to it, so that there is no extra step.
32. As a reader, I want to ask a question about the story and get an answer from its sources, so that I can go deeper when I want to.
33. As a reader, I want the answer to say when the sources don't cover my question, so that I'm not misled.
34. As a reader, I want to save a story and find it on a Saved page, so that I can return to it.

### Left out
35. As a reader, I want a tile that says how many items were left out, so that I can check the filter.
36. As a reader, I want to see left-out items grouped by reason, so that I can judge it quickly.
37. As a reader, I want to keep a left-out item, so that a wrong decision is easy to correct.

### Trust and cost
38. As the owner, I want every item to reach the front page or Left out, so that a model mistake never loses one.
39. As the owner, I want the front page to be built even when Claude is unavailable, so that I always have something to read.
40. As the owner, I want a monthly spending limit that the app enforces, so that a fault can't become a bill.
41. As the owner, I want to see this month's Claude spending by step, so that I know what costs money.
42. As the owner, I want text in an article to be unable to instruct the model to do anything, so that sources can't manipulate my page.
43. As the owner, I want images served from my own storage, so that sites don't see when I read.
44. As the developer, I want to rebuild an edition from stored items without fetching again, so that I can improve prompts on real data.

## Implementation Decisions

### Article text module
- Given an item, returns the article's plain text and preview image, through safe fetch. Skipped when the feed already carries the full text. A paywall, a refusal or a page with no article falls back to the excerpt, and the item records which of the two it has.
- Images are re-encoded to a bounded size and stored by content hash. Only common raster formats are accepted.

### Join module
- Pure and without a model. Normalises links (tracking parameters, fragments, scheme, trailing slash), merges items with the same link or the same title on the same site, and attaches a post to the article it links to. Similar but not identical titles are left to grouping.
- Keeps an index of links from the last 60 days, so a post can join an article collected earlier.

### Claude module
- The only place that calls Claude, through the official C# SDK. Takes a step name, instructions, data and a JSON schema. Returns a validated result or a typed failure.
- Models per step are settings. Defaults: `claude-haiku-5-5` for screening and summaries, `claude-opus-5-5` for editions and Ask.
- Uses structured outputs. Assistant prefill and forced tool choice aren't available on these models. Haiku runs with thinking disabled. Opus 5.5 always thinks, so its depth is set with effort, starting at medium.
- Haiku prompts stay under 100,000 tokens, because above that its price is five times higher.
- A refusal or a cut-off answer is a typed failure, handled by the calling step.
- Every call records step, model, tokens and cost. Before each call the month's total is compared with a limit (default $20). At the limit no calls are made, the page says so, and the fallbacks below apply. A hard limit in the Claude Console is recommended as well.
- Source text is passed as data, clearly separated from instructions. The model has no tools. Results contain only known IDs, fixed choices and short plain text. Unknown IDs are dropped, and text is always shown as text.

### Screening module
- Items in groups of up to 20. For each: keep or leave out, a short reason, topics from the configured list, a kind (article, release, podcast, post, advisory), and whether it needs action.
- Verdicts are a separate append-only log beside the item log, because log lines can't be changed. The latest verdict wins.
- **Fails open.** An item missing from the answer is asked about once more. If that fails, it's kept with the reason "not screened".

### Edition module
- *Changed in December 2026:* one edition a day, at an hour everyone chooses; see the editing spec.
- Runs inside the collector when an edition slot has passed (default 06:00, 12:00 and 18:00 in the configured time zone) and at least one item was kept since the last edition.
- Input: newly kept items, and stories active in the last 72 hours. Opus assigns each item to an existing or new story and gives each story a title, subtitle, topic, whether it's developing, and a position with a one-line reason.
- It's told to weigh: coverage by independent sources, fit with my topics, novelty, age, and Boost or Mute. Stories that need action are placed first by code.
- Checked by code: every kept item appears in exactly one story, existing stories are never split or merged, and IDs are known. An item the model omitted becomes a story of its own at the end.
- If the answer is unusable twice, or the spending limit is reached, the edition is built by rule: one story per joined item, ordered by coverage, then Boost, then age.
- Stories are written first and the edition last, as create-only under its slot time. Repeating a run after a crash can't produce a second edition for the same slot.
- An edition holds everything its tiles show, so the front page reads only edition files and my own state.

### Summary module
- Haiku writes three to five sentences from the full texts of a story's sources, capped at about 30,000 tokens per story. Written in the collector for every new story, and again when a story gains a source. Stored in the story.
- If it fails, the story page shows the subtitle and the lead source's excerpt, and the next run tries again.

### Reading module
- Merges the editions after the boundary, newest version of each story first in rank, without repeats.
- **The boundary** is the time of the last edition I've finished with. It moves in two ways: when I press "Mark read", to the newest edition on the page; or when a new visit starts, to the newest edition shown in the previous visit. A visit ends after four hours without activity. Opening a story, returning, reloading or looking at a past day doesn't move it.
- Undo restores the previous boundary.
- Boundary, saved stories and kept items are in my state document, changed only through the storage module's update operation. What I open is an append-only event log. The "last opened" highlight is kept in the browser.

### Story page and Ask
- Summary, sources, Save and Ask, as in the approved design with the long explainer sections removed.
- Ask sends the story's stored texts and my question to Opus and streams the answer. It's limited to 20 questions a day and 1,000 characters each, and isn't stored. This is the only time the web app calls Claude.

### Replay
- A command in the collector program rebuilds screening and editions for a range of days into a separate location, from stored items only. It prints the expected cost and needs confirmation before it calls Claude.

## Testing Decisions

- Good tests describe outcomes: given these items and this model answer, these stories are in the edition in this order. They don't compare prompt wording.
- **Tested:** article text, join, Claude module, screening, edition, summary.
  - A fake Claude returns scripted answers: valid, missing items, unknown IDs, an item in two stories, a split story, malformed, refused, cut off, timed out.
  - Always checked: every collected item ends up in exactly one story or in Left out.
  - Repeated and interrupted runs for the same slot give one edition.
  - The spending limit: no call is made once it's reached, and the rule-based edition is built.
  - Article text: saved real pages, including a paywall and a page with no article.
  - A source text that contains instructions changes nothing beyond its own item.
- No test calls the real API.
- **Not tested automatically**, as decided with the owner: the reading module and the pages. Their issues carry a manual checklist that covers returning from a story, two devices, a forgotten "Mark read", and Undo.
- Prior art: the collector and storage tests from PRD 1.

## Out of Scope

- The long explainer with sections, diagrams and key numbers. It was designed, then dropped for a short summary. (Changed on 2026-12-22: it is back as the full summary, written when a story is opened, together with its own short version. Editions and full summaries use Sonnet 5.6. See the reading spec.)
- Learning from what I open or save (PRD 4). Events are recorded here but not used yet.
- Boost and Mute controls (PRD 4). The edition accepts weights, all normal for now.
- Edition schedules other than the default slots. The "every morning" and "weekly" choices in the design are dropped.
- Search, embeddings, notifications, and email delivery.
- Storing Ask conversations.

## Further Notes

- Expected volume is tens of items a day once PRD 3 is in. Until then it is too thin for judging ranking.
- Expected Claude cost is $7–17 a month: editions $5–15, summaries about $1, screening under $1, and a few cents per question. Prices per million tokens, input and output: Haiku 5.5 $0.10 and $0.50, Opus 5.5 $4 and $20.
