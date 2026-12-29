# Deployment

One image starts as `web` or `collector <command>`. `infra/main.bicep` describes every resource in one resource group. [Deployment architecture](../../docs/deployment-architecture.md) shows them in a diagram and explains each.
A push to `main` tests, builds, pushes to GitHub's registry and switches the web app and the collector to the new image (`.github/workflows/deploy.yml`).

It is deployed in the resource group `prod-myfeed2-rg-weu`.

## Two ways to deploy
- **The "Deploy to Azure" button** in the [README](../../README.md) opens the Azure portal with `infra/azuredeploy.json`, which is `main.bicep` compiled. It creates every resource and starts the image tagged `latest`. It asks for the Google client and the administrator; everything else has a default. New versions arrive by themselves only once deploying from GitHub is set up.
- **GitHub**, by the steps below, deploys the image of every push to `main` to the resources that the button created. Until `AZURE_CLIENT_ID` is set there, the workflow only publishes the image.

The button needs the repository and its image (the package on GitHub) to be public, because the portal and Azure fetch them without signing in. While they are private, choose "Build your own template in the editor" under https://portal.azure.com/#create/Microsoft.Template, load `infra/azuredeploy.json`, and fill in `registryUser` and `registryToken` too.

`infra/azuredeploy.json` is never edited by hand. After a change of `main.bicep` run `az bicep build -f infra/main.bicep --outfile infra/azuredeploy.json`; CI fails when they differ.

## Google sign-in
Needed for the button. Create a Google OAuth client at https://console.cloud.google.com/auth with a personal Google account:
1. Create a project, then "Get started": app name, support email, audience **External**, contact email.
2. Clients > Create client > **Web application**. Leave the addresses empty for now. Copy the client ID and the secret at once: Google shows the secret only this one time.
3. Audience > **Publish app**. The app asks only for the email address, so Google's limits for apps in testing don't apply, but published is the plain state.
4. After the first deployment, add to the client the `address` output under "Authorized JavaScript origins" and the `callback` output under "Authorized redirect URIs". It can take from five minutes to a few hours to work.

## Deploying from GitHub, set up once
The workflow only switches the image of the web app and the collector, so the resources must exist: use the button first. The image is public, so no registry has to be set up. Don't use "Continuous deployment" in the Azure portal: it would add a second workflow, and it knows only the web app, not the collector.

1. In Bash, signed in with `az login` to the right subscription, run this one line with your resource group. It creates an identity for GitHub, trusts only this repository's `production` environment, and lets it change only this resource group. It prints the values for step 2:
   ```bash
   RG=prod-myfeed2-rg-weu; az identity create -g $RG -n myfeed-github -o none && az identity federated-credential create -g $RG --identity-name myfeed-github -n github --issuer https://token.actions.githubusercontent.com --subject "repo:pvasek@946316/myfeed@1513717942:environment:production" --audiences api://AzureADTokenExchange -o none && az role assignment create --assignee-object-id $(az identity show -g $RG -n myfeed-github --query principalId -o tsv) --assignee-principal-type ServicePrincipal --role Contributor --scope $(az group show -n $RG --query id -o tsv) -o none && echo "AZURE_CLIENT_ID=$(az identity show -g $RG -n myfeed-github --query clientId -o tsv)" && echo "AZURE_TENANT_ID=$(az account show --query tenantId -o tsv)" && echo "AZURE_SUBSCRIPTION_ID=$(az account show --query id -o tsv)" && echo "AZURE_RESOURCE_GROUP=$RG"
   ```
2. In GitHub, add the four printed values under Settings > Secrets and variables > Actions > Variables. None of them is a secret.
3. Run the Deploy workflow on `main`.

The numbers in the subject are the IDs of the owner and the repository. GitHub uses them [for repositories created after 15 July 2026](https://docs.github.com/en/actions/reference/security/oidc). If the sign-in fails, its error shows the subject that GitHub sent; the credential must match it exactly.

A change of `main.bicep` is not deployed by the workflow. Apply it by hand, with the button's template, to the same resource group with the image of the wanted commit and the first deployment's `budgetStart`.

If the image becomes private, create a GitHub token (classic, `read:packages`) and apply the template with `registryUser` and `registryToken`. When the token expires, a new copy of the app and the collector cannot start until it is replaced.

## Facts
- The web app always runs exactly one replica (`minReplicas: 1`), so that it opens fast. It is billed all month, mostly at the idle rate. Before it takes requests, it puts the administrator's front page together once (at most 20 seconds), so that the slow first sign-in to the storage doesn't fall on a reader; after a deployment the old version answers until then. The collector job runs every two hours (UTC) with a 90-minute limit and no retry.
- Storage has versioning, a 14-day rule for old versions, no shared keys and no hierarchical namespace.
- Nobody's Claude key or X token is part of the deployment. People enter them in the app, which keeps them in Key Vault with the managed identity ([Settings](settings.md)). The registry token and Google secret are platform secrets.
- A budget warns by email at $5 and $10.
- The image starts through `tini`, and the collector reports a crash and ends with code 70. Without that a crash would hang the container until the job's time limit.
