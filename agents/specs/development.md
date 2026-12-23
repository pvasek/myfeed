# Development

- `web/`: React UI. `npm test`, `npm run build` (into the web app), `npm run dev` (proxies to the web app).
- `src/YourFeed.Web`: serves the UI and the API. `dotnet run --project src/YourFeed.Web` listens on http://localhost:5080.
- `src/YourFeed.Collector`: runs to completion.
- `dotnet test` runs all .NET tests. CI runs both suites and the UI build.

## Secrets on the laptop
Both programs read user secrets with the ID `yourfeed`, from `~/.microsoft/usersecrets/yourfeed/secrets.json` (the web app in development only). Environment variables win over it. `Storage:Folder` and `TimeZone` are set there, so both programs use the same data without further settings. Tests never read this file. The Claude key is `Claude:ApiKey`; while it is empty or still the placeholder in angle brackets, Claude is never called. `X:BearerToken` works the same way for X. `Auth:AdminEmail` is the administrator; nobody signs in on the laptop, so there it is only shown. In Azure both come from Key Vault.
