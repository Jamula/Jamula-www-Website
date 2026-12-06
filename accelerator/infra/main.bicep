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

@description('Existing Azure Container Registry name in the target resource group that hosts containerImage.')
@minLength(5)
@maxLength(50)
param containerRegistryName string

@description('Azure Container Registry login server FQDN (for example <acrName>.azurecr.io).')
@minLength(5)
param containerRegistryServer string = '${containerRegistryName}.azurecr.io'

@description('Optional HTTPS OTLP collector endpoint inside the client boundary; leave empty to disable OTLP export.')
param otlpEndpoint string = ''

@description('Maximum Container App replicas. Defaults to 1; scaling above 1 requires replacing the default in-memory IDeploymentQuotaStore with a deployment-keyed durable shared store so quota reservations and kill-switch state are shared across replicas.')
@minValue(1)
param maxReplicas int = 1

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
var vnetName = 'vnet-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var containerAppsSubnetName = 'snet-cae'
var privateEndpointsSubnetName = 'snet-pe'
var keyVaultName = 'kv-jrag-${take(resourceToken, 12)}'
var keyVaultPrivateEndpointName = 'pe-kv-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var keyVaultPrivateDnsZoneName = 'privatelink.vaultcore.azure.net'
var logAnalyticsName = 'law-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var containerEnvName = 'cae-jamula-rag-${environmentName}-${take(resourceToken, 6)}'
var containerAppName = 'ca-jamula-rag-${environmentName}-${take(resourceToken, 6)}'

// Built-in Key Vault Secrets User role definition ID.
var keyVaultSecretsUserRoleId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '4633458b-17de-408a-b874-0445c86b69e6'
)

// Built-in AcrPull role definition ID.
var acrPullRoleId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '7f951dda-4ed3-4680-a7ca-43fe172d538d'
)

resource containerRegistry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: containerRegistryName
}

resource managedIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: managedIdentityName
  location: location
}

resource vnet 'Microsoft.Network/virtualNetworks@2023-11-01' = {
  name: vnetName
  location: location
  properties: {
    addressSpace: {
      addressPrefixes: [
        '10.10.0.0/22'
      ]
    }
    subnets: [
      {
        name: containerAppsSubnetName
        properties: {
          addressPrefix: '10.10.0.0/23'
          delegations: [
            {
              name: 'Microsoft.App.environments'
              properties: {
                serviceName: 'Microsoft.App/environments'
              }
            }
          ]
        }
      }
      {
        name: privateEndpointsSubnetName
        properties: {
          addressPrefix: '10.10.2.0/27'
          privateEndpointNetworkPolicies: 'Disabled'
        }
      }
    ]
  }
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
    publicNetworkAccess: 'Disabled'
    networkAcls: {
      defaultAction: 'Deny'
      bypass: 'None'
    }
  }
}

resource keyVaultPrivateDnsZone 'Microsoft.Network/privateDnsZones@2020-06-01' = {
  name: keyVaultPrivateDnsZoneName
  location: 'global'
}

resource keyVaultPrivateDnsZoneLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2020-06-01' = {
  parent: keyVaultPrivateDnsZone
  name: '${vnetName}-link'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: {
      id: vnet.id
    }
  }
}

resource keyVaultPrivateEndpoint 'Microsoft.Network/privateEndpoints@2023-11-01' = {
  name: keyVaultPrivateEndpointName
  location: location
  properties: {
    subnet: {
      id: vnet.properties.subnets[1].id
    }
    privateLinkServiceConnections: [
      {
        name: '${keyVaultPrivateEndpointName}-conn'
        properties: {
          privateLinkServiceId: keyVault.id
          groupIds: [
            'vault'
          ]
        }
      }
    ]
  }
}

resource keyVaultPrivateDnsZoneGroup 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2023-11-01' = {
  parent: keyVaultPrivateEndpoint
  name: 'default'
  properties: {
    privateDnsZoneConfigs: [
      {
        name: 'privatelink-vaultcore-azure-net'
        properties: {
          privateDnsZoneId: keyVaultPrivateDnsZone.id
        }
      }
    ]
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

resource acrPullAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(containerRegistry.id, managedIdentity.id, acrPullRoleId)
  scope: containerRegistry
  properties: {
    roleDefinitionId: acrPullRoleId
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
    vnetConfiguration: {
      infrastructureSubnetId: vnet.properties.subnets[0].id
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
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
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      registries: [
        {
          server: containerRegistryServer
          identity: managedIdentity.id
        }
      ]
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
        maxReplicas: maxReplicas
      }
    }
  }
  dependsOn: [
    keyVaultSecretsUserAssignment
    keyVaultPrivateDnsZoneLink
    keyVaultPrivateDnsZoneGroup
    acrPullAssignment
  ]
}

output managedIdentityClientId string = managedIdentity.properties.clientId
output keyVaultUri string = keyVault.properties.vaultUri
output containerAppFqdn string = acceleratorApi.properties.configuration.ingress.fqdn
