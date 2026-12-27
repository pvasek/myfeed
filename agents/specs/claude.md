# Claude

All calls go through one module, which takes a step, instructions, data and the shape of the answer.

- **Steps and models:** screening, short summaries, sites without a feed and learning `claude-haiku-5-5` without thinking; editions and full summaries `claude-sonnet-5-6`, Ask and finding people `claude-opus-5-5` (both always think, effort medium). For each step everyone can choose Haiku 5.5, Sonnet 5.6 or Opus 5.5 instead. Only Haiku can do without thinking; the others get 8,000 more tokens for it.
- Instructions are the app's own words. Text from sources is only ever data (JSON). The model has no tools. Answers are structured output; IDs and choices are checked, text is shortened and shown as text.
- A refusal, a cut-off answer, an answer of the wrong shape, an unreadable answer, an error and the spending limit are failures that the calling step handles. Every call uses the key of the person it is for ([Settings](settings.md)). Without one it fails, and everything that can do without Claude still works.
- **Spending:** every call is recorded with step, model, tokens and cost, also when its answer is unusable. Before each call the month's total (UTC) is compared with the limit ($20 unless changed). At the limit nothing is asked and the page says so. Calls already running can pass the limit slightly. Haiku costs five times more above 100,000 input tokens. A model without a known price counts as the most expensive.
- No test calls the real API; the SDK adapter is tested against a local stand-in.
