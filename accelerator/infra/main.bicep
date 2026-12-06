targetScope = 'resourceGroup'

@description('Client deployment environment name (for example prod or staging).')
@minLength(2)
@maxLength(20)
param environmentName string

@description('Azure region inside the client-owned subscription.')
param location string = resourceGroup().location

@description('Client-assigned immutable single-tenant customer UUID (non-secret identifier).')
@minLength(36)
@maxLength(36)
param customerTenantId string

@description('Client Microsoft Entra ID directory tenant GUID (single-tenant only; never common or organizations).')
@minLength(36)
@maxLength(36)
param entraDirectoryTenantId string

@description('Client Microsoft Entra ID application (client) ID registered in the client tenant.')
@minLength(36)
@maxLength(36)
param entraClientId string

@description('Expected Entra ID API audience URI (for example api://<entraClientId>).')
@minLength(5)
param entraAudience string

@description('Container image URI built from accelerator/Api in the client container registry.')
param containerImage string

@description('Optional HTTPS OTLP collector endpoint inside the client boundary; leave empty to disable OTLP export.')
param otlpEndpoint string = ''

@description('Maximum daily requests allowed before the AI kill switch trips.')
@minValue(1)
param maxRequestsPerDeployment int = 1000

@description('Maximum total tokens allowed before the AI kill switch trips.')
@minValue(1)
param maxTotalTokensPerDeployment int = 1000000

@description('Maximum estimated USD spend allowed before the AI kill switch trips.')
param maxEstimatedCostUsd string = '25.00'

var resourceToken = uniqueString(subscription().id, resourceGroup().id, environmentName)
var managedIdentityName = 'id-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var keyVaultName = 'kv-jrag-${take(resourceToken, 12)}'
var logAnalyticsName = 'law-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var containerEnvName = 'cae-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var containerAppName = 'ca-jamula-rag-${environmentName}-${take(resourceToken, 6)}'

// Built-in Key Vault Secrets User role definition ID.
var keyVaultSecretsUserRoleId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '4633458b-17de-408a-b874-0445c86b69e6'
)

resource managedIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: managedIdentityName
  location: location
}

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Deny'
      bypass: 'AzureServices'
    }
  }
}

resource keyVaultSecretsUserAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, managedIdentity.id, keyVaultSecretsUserRoleId)
  scope: keyVault
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleId
    principalId: managedIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource containerAppsEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: containerEnvName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
  }
}

resource acceleratorApi 'Microsoft.App/containerApps@2024-03-01' = {
  name: containerAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: containerAppsEnvironment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'accelerator-api'
          image: containerImage
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: [
            {
              name: 'ASPNETCORE_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'JamulaAccelerator__TenantId'
              value: customerTenantId
            }
            {
              name: 'JamulaAccelerator__DirectoryTenantId'
              value: entraDirectoryTenantId
            }
            {
              name: 'JamulaAccelerator__ClientId'
              value: entraClientId
            }
            {
              name: 'JamulaAccelerator__Audience'
              value: entraAudience
            }
            {
              name: 'JamulaAccelerator__KeyVaultUri'
              value: keyVault.properties.vaultUri
            }
            {
              name: 'JamulaAccelerator__Budget__MaxRequestsPerDeployment'
              value: string(maxRequestsPerDeployment)
            }
            {
              name: 'JamulaAccelerator__Budget__MaxTotalTokensPerDeployment'
              value: string(maxTotalTokensPerDeployment)
            }
            {
              name: 'JamulaAccelerator__Budget__MaxEstimatedCostUsd'
              value: maxEstimatedCostUsd
            }
            {
              name: 'OTEL_EXPORTER_OTLP_ENDPOINT'
              value: otlpEndpoint
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: managedIdentity.properties.clientId
            }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/alive'
                port: 8080
              }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health'
                port: 8080
              }
              initialDelaySeconds: 5
              periodSeconds: 15
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 3
      }
    }
  }
  dependsOn: [
    keyVaultSecretsUserAssignment
  ]
}

output managedIdentityClientId string = managedIdentity.properties.clientId
output keyVaultUri string = keyVault.properties.vaultUri
output containerAppFqdn string = acceleratorApi.properties.configuration.ingress.fqdn
