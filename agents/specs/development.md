# Development

- `web/`: React UI. `npm test`, `npm run build` (into the web app), `npm run dev` (proxies to the web app).
- `src/YourFeed.Web`: serves the UI and the API. `dotnet run --project src/YourFeed.Web` listens on http://localhost:5080.
- `src/YourFeed.Collector`: runs to completion.
- `dotnet test` runs all .NET tests. CI runs both suites and the UI build.

## Signing in on the laptop
Normally nobody signs in there, and the app shows the administrator's feed. To try Google sign-in, the approval of people and their own feeds:

`dotnet run --project src/YourFeed.Web --launch-profile google`

It needs the user secrets `Deploy:GOOGLE_CLIENT_ID` and `Deploy:GOOGLE_CLIENT_SECRET` (only the secret itself, not Google's whole file), and `http://localhost:5080/.auth/login/google/callback` among the client's redirect addresses at Google. While Google's consent screen is in testing, other accounts must be its test users.

## Secrets on the laptop
Both programs read user secrets with the ID `yourfeed`, from `~/.microsoft/usersecrets/yourfeed/secrets.json` (the web app in development only). Environment variables win over it. `Storage:Folder` and `TimeZone` are set there, so both programs use the same data without further settings. Tests never read this file. `Auth:AdminEmail` is the administrator. The app doesn't start without this address when sign-in is skipped.

Claude keys and X tokens are not among these settings. Everyone enters their own on the Settings page ([Settings](settings.md)); on the laptop they are kept in `<Storage:Folder>-keys`.

`collector run` collects for everyone with access. All other commands are for the administrator, or for someone else with `--user <address>` in front.
