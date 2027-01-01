# Tuning

## Weights
- People, channels and topics can be set to Boost or Mute. The nearest setting counts: the channel's, then the person's, then the topics'. A topic setting mutes an item only when all its topics are muted, and never one that needs action. Anything learned counts less than any setting.
- Mute is applied by code when an edition is built. Muted sources are still collected and screened; their items go to Left out as "Muted". An item the reader kept is shown anyway.
- Boost is told to the model, and by rule comes after coverage and before age.
- Screening is told the current topics and which matter more or aren't wanted. `topics.json` in the seed folder is imported once.

## Daily edition
The hour from which the day's edition is due (0 to 23, 6 unless changed). See [Editing](editing.md).

## Length
- Less, Normal and More change what screening and the edition are told, and allow at most 12, 25 or 50 stories in an edition. While many are unread it is fewer ([Editing](editing.md)). What needs action, was kept by hand or adds news to a story always stays, and takes its place from the rest.
- At most five items of one person a day (1 to 100), the highest-ranked. A channel of nobody has no such limit. A story others also carry loses only the item that is too many.
- What doesn't fit is in Left out, with the reason.

## Feedback and what is learned
- More and Less like this can be given, changed and taken back on a story's page. Keeping, saving and opening count less.
- Once a week, when something happened, Haiku turns it into at most 15 sentences of at most 160 characters. It gets titles, outlets and topics, never article text. A new sentence must rest on known events. One the owner edited isn't changed again; one that was deleted, or reworded by the owner, doesn't come back, also with other case or punctuation.
- Sentences reach screening and editions as data, below the settings.
- A story's page says why it is where it is: the edition's reason, and the settings other than Normal that apply to its sources.

## Counts and health
- Once a day, what each channel brought in 60 days and what was kept is counted. Mute is suggested from 10 items with at most a tenth kept, Boost from 5 with at least nine tenths kept.
- Groups: posted in 30 days, in a year, quiet for one to three years, silent for over three; after five failures in a row broken, or unreadable when the site answers with something else or refuses; otherwise unknown. A channel silent for more than six times its usual gap, and at least 30 days, is flagged.
- All silent and broken channels are archived or removed in one step. Undo reverses the last such step, for those that weren't changed since. Neither is read any more; archived ones stay on the page under "Not read", removed ones don't. A restored channel is tried at once.
- Five broken or moved feeds are looked into in every run, each once in 30 days: where they say they moved, or else their site's feeds. Evidence is posts collected from the old address, or the same title. A confirmed address replaces the old one and the channel keeps everything else.
- Once in 30 days, spread over all runs, people who aren't covered are looked for again (without Claude, which would cost about $4 a month) and channels put aside are read, and come back by themselves when they post again ([Sources](sources.md)).

## Spending
The monthly limit ($0 to $1,000) and the model of each step can be changed and count from the next call. Only Haiku works without thinking, and only where the step doesn't want it. The expected cost of each model goes by the tokens used in the last 30 days, once there are three days of use.

## Usage
- The page "Usage" (`/usage`, in the account menu; `/usage/2026-11` for an earlier month) has the expected cost of the month, Claude and X with their limits, a column for every day, and what was made or downloaded: posts and people on X, and for each step of Claude how many and at what cost. Pressing a day shows only that one. Every recorded call stands for one thing, also when its answer was of no use, because it was paid for.
- **Expected:** what was used, plus an average day for the rest of the month. The average starts with the first use in the last 14 days, days without use included. Today isn't over, so it counts only when nothing else is known. Finding people (step `resolve`, and accounts on X) is paid once for each and left out. Without a key nothing more is expected. Below seven days the page calls it a rough guess.
- Nothing is expected beyond a limit, because reading and asking stop there; the day on which that would happen is told.
- Months and days are UTC, as for the limits. Costs go by list prices.
