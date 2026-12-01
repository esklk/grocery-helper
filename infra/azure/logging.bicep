@description('Azure region for the Log Analytics workspace.')
param location string = resourceGroup().location

@description('Name of the Container Apps environment.')
param environmentName string = 'grocery-helper-env'

var suffix = take(uniqueString(subscription().id, resourceGroup().id), 12)
var logAnalyticsWorkspaceName = 'grocery-helper-logs-${suffix}'

resource logAnalyticsWorkspace 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: logAnalyticsWorkspaceName
  location: location
  properties: {
    retentionInDays: 30
    sku: {
      name: 'PerGB2018'
    }
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: environmentName
}

resource environmentDiagnosticSettings 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'grocery-helper-logs'
  scope: environment
  properties: {
    workspaceId: logAnalyticsWorkspace.id
    logs: [
      {
        category: 'ContainerAppConsoleLogs'
        enabled: true
      }
      {
        category: 'ContainerAppSystemLogs'
        enabled: true
      }
    ]
  }
}

output logAnalyticsWorkspaceName string = logAnalyticsWorkspace.name
