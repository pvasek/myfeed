// Everything Your feed needs in one resource group. See agents/specs/deployment.md.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
@description('Image in GitHub\'s registry, with tag.')
param image string
param registryUser string
@secure()
param registryToken string
param googleClientId string
@secure()
param googleClientSecret string
@secure()
param claudeApiKey string
@secure()
@description('Token of an app on X. Empty means X is not read.')
param xBearerToken string = ''
@description('Google account of the administrator, who approves everyone else in the app. Empty means nobody is the administrator.')
param adminEmail string
param budgetEmail string
param timeZone string = 'Europe/Berlin'
@description('First day of the month of the first deployment, e.g. 2026-12-01. Keep it the same afterwards.')
param budgetStart string

var suffix = uniqueString(resourceGroup().id)
var blobContributor = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
var secretsUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'yourfeed'
  location: location
}

// ---- Storage. No hierarchical namespace: versioning doesn't support it.
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'yourfeed${suffix}'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    supportsHttpsTrafficOnly: true
    isHnsEnabled: false
  }
}
resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: { isVersioningEnabled: true }
}
resource data 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: 'data'
}
resource lifecycle 'Microsoft.Storage/storageAccounts/managementPolicies@2023-05-01' = {
  parent: storage
  name: 'default'
  dependsOn: [ blobs ]
  properties: {
    policy: {
      rules: [
        {
          name: 'drop-old-versions'
          enabled: true
          type: 'Lifecycle'
          definition: {
            filters: { blobTypes: [ 'blockBlob' ] }
            actions: { version: { delete: { daysAfterCreationGreaterThan: 14 } } }
          }
        }
      ]
    }
  }
}
resource blobAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storage
  name: guid(storage.id, identity.id, 'blob')
  properties: { roleDefinitionId: blobContributor, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}

// ---- Secrets. The app and the job read them in code with the identity.
resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'yourfeed-${suffix}'
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
  }
}
resource claudeSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'Claude--ApiKey'
  properties: { value: claudeApiKey }
}
resource xSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (!empty(xBearerToken)) {
  parent: vault
  name: 'X--BearerToken'
  properties: { value: xBearerToken }
}
resource vaultAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, identity.id, 'secrets')
  properties: { roleDefinitionId: secretsUser, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}

// ---- Containers
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'yourfeed'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30, workspaceCapping: { dailyQuotaGb: json('0.1') } }
}
resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'yourfeed'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: { customerId: logs.properties.customerId, sharedKey: logs.listKeys().primarySharedKey }
    }
  }
}

var registries = [ { server: 'ghcr.io', username: registryUser, passwordSecretRef: 'registry-token' } ]
var settings = [
  { name: 'Storage__Blob', value: '${storage.properties.primaryEndpoints.blob}${data.name}' }
  { name: 'KeyVault', value: vault.properties.vaultUri }
  { name: 'AZURE_CLIENT_ID', value: identity.properties.clientId }
  { name: 'TimeZone', value: timeZone }
]

resource web 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'yourfeed'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  dependsOn: [ blobAccess, vaultAccess ]
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      ingress: { external: true, targetPort: 8080, allowInsecure: false }
      registries: registries
      secrets: [
        { name: 'registry-token', value: registryToken }
        { name: 'google-client-secret', value: googleClientSecret }
      ]
    }
    template: {
      scale: { minReplicas: 0, maxReplicas: 1 }
      containers: [
        {
          name: 'web'
          image: image
          args: [ 'web' ]
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: concat(settings, [ { name: 'Auth__AdminEmail', value: adminEmail } ])
        }
      ]
    }
  }
}
resource signIn 'Microsoft.App/containerApps/authConfigs@2024-03-01' = {
  parent: web
  name: 'current'
  properties: {
    platform: { enabled: true }
    globalValidation: { unauthenticatedClientAction: 'RedirectToLoginPage', redirectToProvider: 'google' }
    identityProviders: {
      google: {
        enabled: true
        registration: { clientId: googleClientId, clientSecretSettingName: 'google-client-secret' }
        login: { scopes: [ 'openid', 'email' ] }
      }
    }
    login: { cookieExpiration: { convention: 'FixedTime', timeToExpiration: '30.00:00:00' } }
  }
}

resource collector 'Microsoft.App/jobs@2024-03-01' = {
  name: 'yourfeed-collector'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  dependsOn: [ blobAccess, vaultAccess ]
  properties: {
    environmentId: environment.id
    configuration: {
      triggerType: 'Schedule'
      scheduleTriggerConfig: { cronExpression: '0 */2 * * *', parallelism: 1, replicaCompletionCount: 1 }
      replicaTimeout: 1800
      replicaRetryLimit: 0
      registries: registries
      secrets: [ { name: 'registry-token', value: registryToken } ]
    }
    template: {
      containers: [
        {
          name: 'collector'
          image: image
          args: [ 'collector', 'run' ]
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: settings
        }
      ]
    }
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: 'yourfeed'
  properties: {
    category: 'Cost'
    amount: 10
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStart }
    notifications: {
      half: { enabled: true, operator: 'GreaterThan', threshold: 50, contactEmails: [ budgetEmail ] }
      full: { enabled: true, operator: 'GreaterThan', threshold: 100, contactEmails: [ budgetEmail ] }
    }
  }
}

output address string = 'https://${web.properties.configuration.ingress.fqdn}'
output callback string = 'https://${web.properties.configuration.ingress.fqdn}/.auth/login/google/callback'
