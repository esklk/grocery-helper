@description('Azure region for the deployment.')
param location string = resourceGroup().location

@description('Initial container image. Leave empty to provision dependencies before bootstrapping the image.')
param containerImage string = ''

@description('Name of the existing Key Vault containing the application secrets.')
param keyVaultName string

@description('Resource group containing the existing Key Vault.')
param keyVaultResourceGroup string = resourceGroup().name

@description('Key Vault secret name containing the Telegram bot token.')
param telegramTokenSecretName string = 'TelegramToken'

@description('Key Vault secret name containing the Telegram enrollment PIN.')
param enrollmentPinSecretName string = 'EnrollmentPin'

@description('LLM provider. Omit or select Disabled to run without an LLM.')
@allowed([
  'Disabled'
  'Gemini'
  'Groq'
])
param llmProvider string = 'Disabled'

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: keyVaultName
  scope: resourceGroup(keyVaultResourceGroup)
}

var suffix = take(uniqueString(subscription().id, resourceGroup().id), 12)
var registryName = 'gh${suffix}'
var registryLoginServer = '${registryName}.azurecr.io'
var storageAccountName = 'ghdata${suffix}'
var environmentName = 'grocery-helper-env'
var containerAppName = 'grocery-helper'
var fileShareName = 'grocery-data'
var storageMountName = 'grocery-data'
var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'
var deployContainerApp = !empty(containerImage)
var llmEnabled = llmProvider != 'Disabled'
var llmApiKeySecretName = llmProvider == 'Gemini' ? 'GeminiToken' : 'GroqToken'
var llmContainerSecretName = 'llm-${toLower(llmProvider)}-api-key'
var llmUrl = llmProvider == 'Gemini'
  ? 'https://generativelanguage.googleapis.com/v1beta/openai/chat/completions'
  : llmProvider == 'Groq'
    ? 'https://api.groq.com/openai/v1/chat/completions'
    : ''
var llmModel = llmProvider == 'Gemini'
  ? 'models/gemini-3.5-flash'
  : llmProvider == 'Groq'
    ? 'qwen/qwen3.8-27b'
    : ''

var appSecrets = concat([
  {
    name: 'enrollment-pin'
    keyVaultUrl: '${keyVault.properties.vaultUri}secrets/${enrollmentPinSecretName}'
    identity: keyVaultIdentity.id
  }
], llmEnabled ? [
  {
    name: llmContainerSecretName
    keyVaultUrl: '${keyVault.properties.vaultUri}secrets/${llmApiKeySecretName}'
    identity: keyVaultIdentity.id
  }
] : [], [
  {
    name: 'telegram-token'
    keyVaultUrl: '${keyVault.properties.vaultUri}secrets/${telegramTokenSecretName}'
    identity: keyVaultIdentity.id
  }
])

var appSecretEnv = concat([
  {
    name: 'Telegram__Token'
    secretRef: 'telegram-token'
  }
  {
    name: 'Telegram__EnrollmentPin'
    secretRef: 'enrollment-pin'
  }
], llmEnabled ? [
  {
    name: 'Llm__ApiKey'
    secretRef: llmContainerSecretName
  }
] : [])

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' = {
  name: registryName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
    anonymousPullEnabled: false
    dataEndpointEnabled: false
    encryption: {
      status: 'disabled'
    }
    policies: {
      azureADAuthenticationAsArmPolicy: {
        status: 'enabled'
      }
    }
    networkRuleBypassAllowedForTasks: false
    roleAssignmentMode: 'LegacyRegistryPermissions'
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
    accessTier: 'TransactionOptimized'
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: environmentName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'azure-monitor'
    }
    peerAuthentication: {
      mtls: {
        enabled: false
      }
    }
    peerTrafficConfiguration: {
      encryption: {
        enabled: false
      }
    }
  }
}

module logging 'logging.bicep' = {
  name: 'configure-container-app-logging'
  params: {
    location: location
    environmentName: environmentName
  }
  dependsOn: [
    environment
  ]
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

resource keyVaultIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'grocery-helper-keyvault'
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

module keyVaultSecretsAssignment 'key-vault-access.bicep' = {
  name: 'grant-container-app-key-vault-secret-access'
  scope: resourceGroup(keyVaultResourceGroup)
  params: {
    keyVaultName: keyVaultName
    principalId: keyVaultIdentity.properties.principalId
  }
}

resource containerApp 'Microsoft.App/containerApps@2024-03-01' = if (deployContainerApp) {
  name: containerAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${imageIdentity.id}': {}
      '${keyVaultIdentity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Multiple'
      registries: [
        {
          server: registryLoginServer
          identity: imageIdentity.id
        }
      ]
      secrets: appSecrets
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
          env: concat(
            [
              {
                name: 'Database__Path'
                value: '/data/grocery.db'
              }
            ],
            llmEnabled ? [
              {
                name: 'Llm__Url'
                value: llmUrl
              }
              {
                name: 'Llm__Model'
                value: llmModel
              }
              {
                name: 'Llm__ApiKeyHeader'
                value: 'Authorization'
              }
            ] : [],
            appSecretEnv
          )
          volumeMounts: [
            {
              volumeName: 'grocery-data'
              mountPath: '/data'
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 1
      }
      volumes: [
        {
          name: 'grocery-data'
          storageName: environmentStorage.name
          storageType: 'AzureFile'
          // SQLite on SMB: byte-range locks are unreliable and yield "database is locked".
          // Safe because maxReplicas is 1 (single writer).
          mountOptions: 'nobrl,cache=none,nosharesock'
        }
      ]
    }
  }
  dependsOn: [
    imagePullAssignment
    keyVaultSecretsAssignment
  ]
}

output acrName string = registry.name
output acrLoginServer string = registry.properties.loginServer
output containerAppName string = containerAppName
output environmentName string = environment.name
output storageAccountName string = storageAccount.name
output fileShareName string = fileShare.name
output logAnalyticsWorkspaceName string = logging.outputs.logAnalyticsWorkspaceName
