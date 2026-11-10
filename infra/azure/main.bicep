@description('Azure region for the deployment.')
param location string = resourceGroup().location

@description('Initial container image. Leave empty to provision dependencies before bootstrapping the image.')
param containerImage string = ''

var suffix = take(uniqueString(subscription().id, resourceGroup().id), 12)
var registryName = 'gh${suffix}'
var storageAccountName = 'ghdata${suffix}'
var environmentName = 'grocery-helper-env'
var containerAppName = 'grocery-helper'
var fileShareName = 'grocery-data'
var storageMountName = 'grocery-data'
var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'
var deployContainerApp = !empty(containerImage)

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: registryName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    allowSharedKeyAccess: true
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2023-05-01' existing = {
  parent: storageAccount
  name: 'default'
}

resource fileShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2023-05-01' = {
  parent: fileService
  name: fileShareName
  properties: {
    shareQuota: 100
    enabledProtocols: 'SMB'
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: environmentName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'azure-monitor'
    }
  }
}

var storageAccountKey = storageAccount.listKeys().keys[0].value

resource environmentStorage 'Microsoft.App/managedEnvironments/storages@2024-03-01' = {
  parent: environment
  name: storageMountName
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccountKey
      shareName: fileShare.name
      accessMode: 'ReadWrite'
    }
  }
}

resource imageIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'grocery-helper-acr-pull'
  location: location
}

resource imagePullAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, imageIdentity.id, acrPullRoleId)
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRoleId)
    principalId: imageIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource containerApp 'Microsoft.App/containerApps@2024-03-01' = if (deployContainerApp) {
  name: containerAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${imageIdentity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Multiple'
      registries: [
        {
          server: registry.properties.loginServer
          identity: imageIdentity.id
        }
      ]
      secrets: []
    }
    template: {
      containers: [
        {
          name: 'grocery-helper'
          image: containerImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'Database__Path'
              value: '/data/grocery.db'
            }
          ]
          volumeMounts: [
            {
              volumeName: 'grocery-data'
              mountPath: '/data'
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
      volumes: [
        {
          name: 'grocery-data'
          storageName: environmentStorage.name
          storageType: 'AzureFile'
        }
      ]
    }
  }
  dependsOn: [
    imagePullAssignment
  ]
}

output acrName string = registry.name
output acrLoginServer string = registry.properties.loginServer
output containerAppName string = containerAppName
output environmentName string = environment.name
output storageAccountName string = storageAccount.name
output fileShareName string = fileShare.name
