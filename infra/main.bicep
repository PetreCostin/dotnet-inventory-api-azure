// Azure infrastructure for the Inventory API:
// App Service (Linux, .NET 10) + Application Insights + Log Analytics.
// Deploy: az deployment group create -g <resource-group> -f infra/main.bicep

@description('Globally unique name of the web app (becomes <name>.azurewebsites.net).')
param appName string = 'inventory-${uniqueString(resourceGroup().id)}'

@description('Azure region. Defaults to the resource group region.')
param location string = resourceGroup().location

@description('App Service plan tier. F1 is free (no always-on). B1 is the cheapest always-on tier.')
@allowed([
  'F1'
  'B1'
  'S1'
])
param planSku string = 'B1'

var tags = {
  project: 'inventory-api'
  managedBy: 'bicep'
}

resource logs 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: '${appName}-logs'
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${appName}-insights'
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
  }
}

resource plan 'Microsoft.Web/serverfarms@2022-09-01' = {
  name: '${appName}-plan'
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: planSku
  }
  properties: {
    reserved: true // required for Linux plans
  }
}

resource web 'Microsoft.Web/sites@2022-09-01' = {
  name: appName
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: planSku != 'F1'
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      healthCheckPath: '/health'
      appSettings: [
        {
          name: 'ASPNETCORE_ENVIRONMENT'
          value: 'Production'
        }
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: insights.properties.ConnectionString
        }
        {
          // /home is persistent storage on App Service, so the database survives restarts and deploys
          name: 'ConnectionStrings__Inventory'
          value: 'Data Source=/home/data/inventory.db'
        }
      ]
    }
  }
}

output webAppName string = web.name
output url string = 'https://${web.properties.defaultHostName}'
