# Collecting

The collector program runs a command to completion. `run` collects from every channel once, for everyone with access, one person after the other, each with their own sources and keys. If it fails for one, it goes on with the others and ends with an error code. Its output names nobody.

## Safe fetch
Every request to a source goes through one module.
- HTTP and HTTPS only. After name resolution and at connection time, every address must be on the public internet; one internal address among several refuses the name. The same check applies to each of at most five redirects.
- Limits: 10 s to connect, 30 s per request, 5 MB after decompression, eight requests in parallel, one at a time per host.
- Stored validators are sent; "not modified" is reported as unchanged. A permanent redirect is reported as a move. `Retry-After` is reported.
- A generic client name, no cookies, no referrer, nothing personal.
- Every failure has a reason in plain words.

## Feeds
- RSS 2.0, RSS 1.0 (RDF), Atom and JSON Feed, in their declared encoding, at most 1,000 entries. Document types and entities are never processed. Control characters and HTML's named characters are repaired. Anything else fails as "not a feed".
- An entry is identified by the feed's identifier, else its link, else its title. Without a title it is shown under its first words; with nothing to show it is skipped.
- Titles and excerpts are plain text. Links are absolute HTTP or HTTPS, or absent.
- Dates are read in many broken forms. A date before 1990 or unreadable is no date.

## A run
- **First fetch of a channel:** only entries dated in the last seven days are stored. Everything else, including undated entries, is marked as seen.
- **Later fetches:** an entry is new when it is not on the channel's seen list and is undated or dated in the last 30 days. (A feed that renames all its old entries adds nothing.)
- An undated or future entry gets the time it was first seen.
- The **seen list** is per channel. An entry stays on it while the feed lists it, and for 90 days after that.
- Order of writes: items, seen list, health with validators, run summary. A crash repeats work and never loses any; readers drop repeated items by ID.
- A channel that asked to be left alone is skipped until then, at most seven days. A failure to read affects only that channel; a failure to store ends the run.
- Items are logged by day of collection (UTC). The list in the app groups them by day of publication in the configured time zone.
- **One run at a time** for each person. A run takes a 60-second lease and renews it every 20 seconds. A run that can't take it exits without doing anything. A run that loses it is stopped.
- **Build now** ([Settings](settings.md)) is a run in the web app, for one person and under the same lease: collect, screen, get the articles, build the edition and write the short and full summaries. Learning, counts and looking for people and new addresses are left to the regular run.

## Import
`import <folder>` reads `subscriptions.opml` from the seed folder, which is outside the repository. Feeds become channels with their title and folder labels. Addresses that differ only in scheme, `www`, default port, fragment or trailing slash are the same channel. Repeating the import adds nothing; a damaged file changes nothing; entries that aren't web addresses are skipped and counted.

## Health
Per channel: last attempt, success and new item, newest date listed, failures in a row, and the latest reason in plain words. After five failures in a row a channel is tried once a day; a success restores the normal pace. An unexpected fault in one channel is a failure of that channel only.

## Comparing places
`report <place>` records how every channel answers from here, without collecting. `compare <a> <b>` lists channels that work in only one of two reports. **Open:** the report from Azure has not been made yet; a laptop report over real feeds was run on 29 November 2026.
