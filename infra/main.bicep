@description('Location for all resources')
param location string = resourceGroup().location

@description('Function App name')
param functionAppName string = 'accentra-mac-dl'

@description('Function App storage account name (for internal use)')
param functionStorageAccountName string = 'accentramacdlfunc'

@description('Application Insights name')
param appInsightsName string = '${functionAppName}-insights'

@description('Comma-separated public IPs (v4 and/or v6) to exclude from download activity logging -- e.g. the maintainers own machine, so manual testing does not pollute real activity counts. Intentionally not committed with a real value (this repo is public); pass at deploy time instead.')
param excludedIps string = ''

// ============================================================================
// App Service Plan (Linux Consumption)
// ============================================================================

resource appServicePlan 'Microsoft.Web/serverfarms@2023-01-01' = {
  name: '${functionAppName}-plan'
  location: location
  kind: 'linux'
  sku: {
    name: 'Y1'
    tier: 'Dynamic'
  }
  properties: {
    reserved: true // Linux
  }
}

// Function App Storage Account (for internal use - requires shared key for Linux consumption content share)
resource functionStorageAccount 'Microsoft.Storage/storageAccounts@2023-01-01' = {
  name: functionStorageAccountName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: true // Required for Linux consumption plan content share
    minimumTlsVersion: 'TLS1_2'
  }
}

// Container for download activity logging (one append blob per UTC day,
// read back by the /stats endpoint) -- plain blobs instead of Application
// Insights custom events by design.
resource downloadsContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-01-01' = {
  name: '${functionStorageAccount.name}/default/downloads'
  properties: {
    publicAccess: 'None'
  }
}

// ============================================================================
// Application Insights
// ============================================================================

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
  }
}

// ============================================================================
// Function App
// ============================================================================

resource functionApp 'Microsoft.Web/sites@2023-01-01' = {
  name: functionAppName
  location: location
  kind: 'functionapp,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'Node|20'
      appSettings: [
        {
          name: 'AzureWebJobsStorage'
          value: 'DefaultEndpointsProtocol=https;AccountName=${functionStorageAccount.name};EndpointSuffix=${environment().suffixes.storage};AccountKey=${functionStorageAccount.listKeys().keys[0].value}'
        }
        {
          name: 'WEBSITE_CONTENTAZUREFILECONNECTIONSTRING'
          value: 'DefaultEndpointsProtocol=https;AccountName=${functionStorageAccount.name};EndpointSuffix=${environment().suffixes.storage};AccountKey=${functionStorageAccount.listKeys().keys[0].value}'
        }
        {
          name: 'WEBSITE_CONTENTSHARE'
          value: toLower(functionAppName)
        }
        {
          name: 'FUNCTIONS_EXTENSION_VERSION'
          value: '~4'
        }
        {
          name: 'FUNCTIONS_WORKER_RUNTIME'
          value: 'node'
        }
        {
          name: 'WEBSITE_NODE_DEFAULT_VERSION'
          value: '~20'
        }
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: appInsights.properties.ConnectionString
        }
        {
          // Download activity is logged as plain blobs (see downloadsContainer),
          // read via the Function's own Managed Identity -- no connection
          // string/key needed, just the account's blob endpoint.
          name: 'DOWNLOADS_STORAGE_ACCOUNT_URL'
          value: 'https://${functionStorageAccount.name}.blob.${environment().suffixes.storage}'
        }
        {
          name: 'EXCLUDED_IPS'
          value: excludedIps
        }
        {
          name: 'WEBSITE_RUN_FROM_PACKAGE'
          value: '1'
        }
        {
          name: 'SCM_DO_BUILD_DURING_DEPLOYMENT'
          value: 'false'
        }
      ]
    }
  }
}

// ============================================================================
// RBAC Role Assignments for Function App
// ============================================================================

// Storage Blob Data Owner role for Function App on its internal storage
resource functionStorageBlobOwnerRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(functionStorageAccount.id, functionApp.id, 'Storage Blob Data Owner')
  scope: functionStorageAccount
  properties: {
    principalId: functionApp.identity.principalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b')
    principalType: 'ServicePrincipal'
  }
}

// Storage Account Contributor role for Function App on its internal storage
resource functionStorageAccountContributorRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(functionStorageAccount.id, functionApp.id, 'Storage Account Contributor')
  scope: functionStorageAccount
  properties: {
    principalId: functionApp.identity.principalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '17d1049b-9a84-46fb-8f53-869881c3d3ab')
    principalType: 'ServicePrincipal'
  }
}

// ============================================================================
// Outputs
// ============================================================================

output functionAppName string = functionApp.name
output functionAppUrl string = 'https://${functionApp.properties.defaultHostName}'
output functionAppPrincipalId string = functionApp.identity.principalId
output appInsightsName string = appInsights.name
output appInsightsAppId string = appInsights.properties.AppId
