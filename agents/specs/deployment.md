# Deployment

One image starts as `web` or `collector <command>`. `infra/main.bicep` describes every resource in one resource group. [Deployment architecture](../../docs/deployment-architecture.md) shows them in a diagram and explains each.
A push to `main` tests, builds, pushes to GitHub's registry and deploys (`.github/workflows/deploy.yml`).

**Not deployed yet.** The steps below need the owner.

## Two ways to deploy
- **The "Deploy to Azure" button** in the [README](../../README.md) opens the Azure portal with `infra/azuredeploy.json`, which is `main.bicep` compiled. It creates every resource and starts the image tagged `latest`. It asks for the Google client and the administrator; everything else has a default. New versions don't arrive by themselves: deploy again to the same resource group with the image of the wanted commit and the first deployment's `budgetStart`.
- **GitHub**, by the steps below, deploys every push to `main`. Until `AZURE_CLIENT_ID` is set there, the workflow only publishes the image.

The button needs the repository and its image (the package on GitHub) to be public, because the portal and Azure fetch them without signing in. While they are private, choose "Build your own template in the editor" under https://portal.azure.com/#create/Microsoft.Template, load `infra/azuredeploy.json`, and fill in `registryUser` and `registryToken` too.

`infra/azuredeploy.json` is never edited by hand. After a change of `main.bicep` run `az bicep build -f infra/main.bicep --outfile infra/azuredeploy.json`; CI fails when they differ.

## Google sign-in
Needed for both ways. Create a Google OAuth client at https://console.cloud.google.com/auth with a personal Google account:
1. Create a project, then "Get started": app name, support email, audience **External**, contact email.
2. Clients > Create client > **Web application**. Leave the addresses empty for now. Copy the client ID and the secret at once: Google shows the secret only this one time.
3. Audience > **Publish app**. The app asks only for the email address, so Google's limits for apps in testing don't apply, but published is the plain state.
4. After the first deployment, add to the client the `address` output under "Authorized JavaScript origins" and the `callback` output under "Authorized redirect URIs". It can take from five minutes to a few hours to work.

## Deploying from GitHub, set up once
1. Choose the Azure subscription (a personal one, not an employer's) and create a resource group. Register the resource providers once with your own account, because GitHub's identity has no rights on the subscription: `for p in App OperationalInsights Storage KeyVault ManagedIdentity Consumption; do az provider register -n Microsoft.$p; done`
2. Create an Entra app registration with a federated credential for this repository's `production` environment, with Owner on the resource group (role assignments need it).
3. Create the Google OAuth client, steps 1 to 3 above.
4. If the image is private, create a GitHub token (classic, `read:packages`). **Write its expiry here: ________.** When it expires, a new copy of the app and the collector cannot start. To renew: create a new one, replace the `REGISTRY_TOKEN` secret, run the Deploy workflow.
5. In GitHub, create the environment `production` with the variables and secrets listed under "What you supply" in [Deployment architecture](../../docs/deployment-architecture.md).
6. Run the Deploy workflow. Do step 4 of Google sign-in, sign in, and confirm which identity header carries the email; write it into [sign-in](sign-in.md). Go through the setup, where you enter your own Claude key, and then approve everyone else in the app.

## Facts
- The web app always runs exactly one replica (`minReplicas: 1`), so that it opens fast. It is billed all month, mostly at the idle rate. The collector job runs every two hours (UTC) with a 90-minute limit and no retry.
- Storage has versioning, a 14-day rule for old versions, no shared keys and no hierarchical namespace.
- Nobody's Claude key or X token is part of the deployment. People enter them in the app, which keeps them in Key Vault with the managed identity ([Settings](settings.md)). The registry token and Google secret are platform secrets.
- A budget warns by email at $5 and $10.
- The image starts through `tini`, and the collector reports a crash and ends with code 70. Without that a crash would hang the container until the job's time limit.
