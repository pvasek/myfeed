# Settings and setup

Everyone with access has a feed of their own: sources, read marks, saved stories, topics, limits, what was learned, and keys. Nothing is shared.

## Whose data
- Everything of one person lives under `users/<id>/` in the storage. The ID is made from the address and doesn't show it. Each request, and each part of a collector run, gets only that part of the storage; nothing outside it can be named. Only the list of approved people is outside.
- A person who is removed loses access and their keys at once. Their feed stays, in case they come back.
- The app shows nobody the data or keys of others, not even the administrator. Whoever runs the Azure subscription could still read both there.

## Keys
- Everyone enters their own Claude API key and, if they want to read X, their own X bearer token. There is no key for all, and nobody's key is ever used for someone else.
- Keys are secrets named `user-<id>-claude` and `user-<id>-x`: in Key Vault in Azure, and on the laptop as files that only the computer's account can read, in a folder beside the data (`<Storage:Folder>-keys`), so that the data can be copied without them. Removing a key also purges it from the vault.
- A key goes in and is used, but never comes out: pages get only its last four characters.
- When it is saved, a Claude key must start with `sk-ant-`, and Anthropic is asked for its list of models, which is free. A key that Anthropic refuses isn't saved; if Anthropic can't be reached, it is. An X token is checked only for its form, and X's refusal shows in the next run.
- A new key counts from the next call.

## Settings page (`/settings`, in the account menu)
Claude (key, monthly limit, models), X (token, monthly limit, posts of one person a day, Nitter), topics, time of the daily edition, length, and what was learned ([Tuning](tuning.md)). Where news comes from, also who is read on X, is on the Sources page.

The daily edition has a **Build now** button, which the last step of the setup shows too once there is a source. It starts a build in the background, for the reader only ([Editing](editing.md)), and shows whether it is running (until the summaries are written too), ready, had nothing new, met a run that was already going, or failed. The page can be closed meanwhile. The outcome is shown for an hour. Builds of several people happen one after the other. A restart of the web app ends a build; what it had stored is kept, and the next run goes on from there.

## Setup for new people (`/welcome`)
- The front page leads there until the setup is finished or skipped, or an edition exists.
- Steps: Claude key and limit, sources, topics, X (optional), and a summary of what is set and what is missing. Every step can be skipped, all of it can be left for later, and each has its own address, so the browser's Back works. It can be gone through again from the Settings page.
- Sources can also come from another reader's OPML export, here and on the Sources page.
- Without a Claude key the front page says that nothing is sorted or summarized.
