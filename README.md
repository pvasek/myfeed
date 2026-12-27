# My Feed

A personal news reader that collects feeds, sites and social accounts, and lets Claude sort, group and summarize what is new. Everyone who is let in has a feed of their own and uses their own Claude key.

- [Deployment architecture](docs/deployment-architecture.md): what runs in Azure and how it works together
- [Specs](agents/specs/README.md): how the app behaves
- [Development](agents/specs/development.md): running it on your own machine

## Run your own

[![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fpvasek%2Fmyfeed%2Fmain%2Finfra%2Fazuredeploy.json)

The button creates everything the app needs in your Azure subscription and starts it.

1. **Before:** create a Google OAuth client, which signs people in ([how](agents/specs/deployment.md#google-sign-in)). In Azure you need the Owner role.
2. **Press the button.** Create a new resource group and fill in the Google client ID and secret and your Google address as the administrator. The rest can stay as it is.
3. **After:** open **Outputs** of the finished deployment. Add `address` and `callback` to the Google client, then open `address` and sign in. The app asks for your Claude key.

Azure bills by use, with emails at $5 and $10 a month. Claude and X are billed to your own accounts. Deleting the resource group removes the app and all its data.
