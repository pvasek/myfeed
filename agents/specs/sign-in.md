# Sign-in

- Only Google accounts can sign in. Container Apps signs everyone in with Google before a request reaches the app, and the app then checks the verified email.
- There is one administrator: the address in `Auth:AdminEmail`. It isn't stored or changeable in the app. If it is missing or not exactly one address, there is no administrator.
- The administrator approves other addresses on the page "Who has access" (`/access`) and removes them there. They are kept in `access/approved.json` with the time. The list is read on every request, so a removed person is refused at once; browsers are told to ask again for everything except pictures and built files. Only the administrator sees the page's data and changes it; anyone else gets 403.
- Addresses are compared whole, without case, and only plain ASCII ones are accepted. The app sends no invitation.
- Everyone else gets a 403 page that names the account they used and links to sign-out. With no administrator and nobody approved, that is everyone.
- Everyone who gets in has a feed and keys of their own ([Settings](settings.md)). Removing someone deletes their keys and keeps their feed.
- The account button in the header shows the address, "Settings", "Usage", "Who has access" (administrator only) and "Sign out". `/api/me` answers who is reading and whether they are set up.
- The identity is read from `X-MS-CLIENT-PRINCIPAL` (base64 JSON with claims). It must come from Google, carry exactly one email, and have `email_verified` true. **To be confirmed on the first deployment:** Microsoft's page doesn't document the content of this header. If a claim is named differently, the app refuses everyone; it never lets someone in by mistake.
- **On the laptop with Google** (`Auth:LocalGoogle`): the app itself does what Container Apps does in Azure, at the same addresses (`/.auth/login/google`, its `callback`, `/.auth/logout`), and hands over the identity in the same header, after removing any that was sent. The check above is therefore the same. It uses the Google client of the deployment, asks which account to use each time, and lasts 30 days. The header is built by us, so the point to be confirmed above stays open.
- `Auth:Bypass` skips sign-in on the laptop, where the reader counts as the administrator, whose address must be set. The app refuses to start with either of the two outside development or inside Container Apps.
- Requests other than GET and HEAD need an `Origin` equal to the app's host, and `Sec-Fetch-Site`, when sent, must be `same-origin`.
- Every response has a content security policy that allows only the app's own files, plus `nosniff` and `no-referrer`.
