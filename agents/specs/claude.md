# Claude

All calls go through one module, which takes a step, instructions, data and the shape of the answer.

- **Steps and models:** screening and summaries `claude-haiku-5-5` without thinking; editions and Ask `claude-opus-5-5` (always thinks, effort medium).
- Instructions are the app's own words. Text from sources is only ever data (JSON). The model has no tools. Answers are structured output; IDs and choices are checked, text is shortened and shown as text.
- A refusal, a cut-off answer, an unreadable answer, an error and the spending limit are failures that the calling step handles. Without a key every call fails, and everything that can do without Claude still works.
- **Spending:** every call is recorded with step, model, tokens and cost, also when its answer is unusable. Before each call the month's total (UTC) is compared with the limit ($20 unless changed). At the limit nothing is asked and the page says so. Calls already running can pass the limit slightly. Haiku costs five times more above 100,000 input tokens. A model without a known price counts as the most expensive.
- No test calls the real API; the SDK adapter is tested against a local stand-in.
