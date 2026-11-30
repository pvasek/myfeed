# Sign-in

- Container Apps signs everyone in with Google before a request reaches the app. The app then compares the verified email with `Auth:AllowedEmails` (comma-separated, case ignored). Anything else gets a 403 page with a sign-out link. An empty list refuses everyone.
- The identity is read from `X-MS-CLIENT-PRINCIPAL` (base64 JSON with claims). It must come from Google, carry exactly one email, and have `email_verified` true. **To be confirmed on the first deployment:** Microsoft's page doesn't document the content of this header. If a claim is named differently, the app refuses everyone; it never lets someone in by mistake.
- `Auth:Bypass` skips sign-in on the laptop. The app refuses to start with it outside development or inside Container Apps.
- Requests other than GET and HEAD need an `Origin` equal to the app's host, and `Sec-Fetch-Site`, when sent, must be `same-origin`.
- Every response has a content security policy that allows only the app's own files, plus `nosniff` and `no-referrer`.
