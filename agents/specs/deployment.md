# Deployment

One image starts as `web` or `collector <command>`. `infra/main.bicep` describes every resource in one resource group. [Deployment architecture](../../docs/deployment-architecture.md) shows them in a diagram and explains each.
A push to `main` tests, builds, pushes to GitHub's registry and deploys (`.github/workflows/deploy.yml`).

**Not deployed yet.** The steps below need the owner.

## Manual steps, once
1. Choose the Azure subscription (a personal one, not an employer's) and create a resource group. Register the resource providers once with your own account, because GitHub's identity has no rights on the subscription: `for p in App OperationalInsights Storage KeyVault ManagedIdentity Consumption; do az provider register -n Microsoft.$p; done`
2. Create an Entra app registration with a federated credential for this repository's `production` environment, with Owner on the resource group (role assignments need it).
3. Create a Google OAuth client at https://console.cloud.google.com/auth with a personal Google account:
   1. Create a project, then "Get started": app name, support email, audience **External**, contact email.
   2. Clients > Create client > **Web application**. Leave the addresses empty for now. Copy the client ID and the secret at once: Google shows the secret only this one time.
   3. Audience > **Publish app**. The app asks only for the email address, so Google's limits for apps in testing don't apply, but published is the plain state.
   4. After the first deployment, add to the client the `address` output under "Authorized JavaScript origins" and the `callback` output under "Authorized redirect URIs". It can take from five minutes to a few hours to work.
4. Create a GitHub token (classic, `read:packages`). **Write its expiry here: ________.** When it expires, the app cannot start from zero. To renew: create a new one, replace the `REGISTRY_TOKEN` secret, run the Deploy workflow.
5. Create a Claude API key and set a hard monthly limit in the Console.
6. In GitHub, create the environment `production` with the variables and secrets listed under "What you supply" in [Deployment architecture](../../docs/deployment-architecture.md).
7. Run the Deploy workflow. Do 3.4, sign in, and confirm which identity header carries the email; write it into [sign-in](sign-in.md). Then approve everyone else in the app.

## Facts
- The web app runs zero to one replica. The collector job runs every two hours (UTC) with a 30-minute limit and no retry.
- Storage has versioning, a 14-day rule for old versions, no shared keys and no hierarchical namespace.
- The Claude key is in Key Vault and read in code with the managed identity. The registry token and Google secret are platform secrets.
- A budget warns by email at $5 and $10.
- The image starts through `tini`, and the collector reports a crash and ends with code 70. Without that a crash would hang the container until the job's time limit.
