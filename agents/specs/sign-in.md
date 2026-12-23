# Sign-in

- Only Google accounts can sign in. Container Apps signs everyone in with Google before a request reaches the app, and the app then checks the verified email.
- There is one administrator: the address in `Auth:AdminEmail`. It isn't stored or changeable in the app. If it is missing or not exactly one address, there is no administrator.
- The administrator approves other addresses on the page "Who has access" (`/access`) and removes them there. They are kept in `access/approved.json` with the time. The list is read on every request, so a removed person is refused at once; browsers are told to ask again for everything except pictures and built files. Only the administrator sees the page's data and changes it; anyone else gets 403.
- Addresses are compared whole, without case, and only plain ASCII ones are accepted. The app sends no invitation.
- Everyone else gets a 403 page that names the account they used and links to sign-out. With no administrator and nobody approved, that is everyone.
- Everyone who gets in shares one feed: read marks, saved stories, sources and limits are common, and every approved person can change them.
- The account button in the header shows the address, "Who has access" (administrator only) and "Sign out". `/api/me` answers who is reading.
- The identity is read from `X-MS-CLIENT-PRINCIPAL` (base64 JSON with claims). It must come from Google, carry exactly one email, and have `email_verified` true. **To be confirmed on the first deployment:** Microsoft's page doesn't document the content of this header. If a claim is named differently, the app refuses everyone; it never lets someone in by mistake.
- `Auth:Bypass` skips sign-in on the laptop, where the reader counts as the administrator. The app refuses to start with it outside development or inside Container Apps.
- Requests other than GET and HEAD need an `Origin` equal to the app's host, and `Sec-Fetch-Site`, when sent, must be `same-origin`.
- Every response has a content security policy that allows only the app's own files, plus `nosniff` and `no-referrer`.
