// Infra do MCP Master no Azure (resource group mcpmaster-rg). Aplicado inteiro, de forma idempotente,
// a cada push na main pelo .github/workflows/cd.yml; o infra/bootstrap.ps1 aplica só o núcleo, uma vez.
// O Postgres é o servidor compartilhado do database-shared-rg (repositório do Cutout), banco "mcpmaster";
// a connection string chega pronta (secret DB_CONNECTION do environment production do GitHub).
//   deployApp=false → núcleo: logs, Application Insights, ambiente e identidade de pull. Devolve o FQDN que a API terá.
//   deployApp=true  → também a Container App e o Easy Auth (a imagem já precisa estar no ACR).
// A imagem fica no Container Registry compartilhado do registry-shared-rg (repositório do Cutout, infra/shared-registry),
// puxada com a identidade mcpmaster-registry-pull, que tem AcrPull nele (dado pelo infra/registry-access.ps1).

param location string = resourceGroup().location

@description('false no bootstrap e antes de publicar a imagem: o núcleo precisa existir primeiro.')
param deployApp bool = false

@description('Imagem completa da API (<acr>.azurecr.io/mcpmaster-api:<sha>).')
param image string = ''

@description('Container Registry compartilhado de onde a app puxa a imagem (variable ACR_NAME do GitHub).')
param registryName string = ''

@description('Connection string do banco mcpmaster no Postgres compartilhado (SSL obrigatório).')
@secure()
param dbConnection string = ''

@description('Client ID da app registration do Easy Auth (mcpmaster-easyauth).')
param authClientId string = ''

@secure()
param authClientSecret string = ''

@description('Object ID (Entra) do único usuário que entra no painel.')
param ownerObjectId string = ''

// O certificado gerenciado só é emitido se o DNS já existir: CNAME <sub> → FQDN da app e TXT asuid.<sub> com o
// customDomainVerificationId (saída deste Bicep). Crie os dois registros antes de preencher este parâmetro.
@description('Domínio próprio da API (ex.: mcpmaster.tiagoaguiardev.com.br). Vazio: só o endereço padrão.')
param customDomain string = ''

// O Container Apps só emite o certificado para um hostname já adicionado a uma app do ambiente. Por isso o vínculo
// tem duas fases: com false, a app recebe o domínio sem TLS (Disabled) e o certificado é emitido; com true, a app
// passa a usar o certificado (SniEnabled). O cd.yml descobre a fase e reaplica com true quando preciso.
@description('true quando o certificado gerenciado de customDomain já existe (Succeeded) no ambiente.')
param customDomainCertificateReady bool = false

@description('Tag de todos os recursos do MCP Master (filtro de custo por projeto).')
param tags object = {
  application: 'mcpmaster'
}

var suffix = uniqueString(resourceGroup().id)
var apiAppName = 'mcpmaster-api'
var hasCustomDomain = !empty(customDomain)
var managedCertificateName = 'mcpmaster-cert-${take(uniqueString(customDomain), 8)}'
var customDomains = hasCustomDomain
  ? [
      customDomainCertificateReady
        ? {
            name: customDomain
            bindingType: 'SniEnabled'
            certificateId: '${env.id}/managedCertificates/${managedCertificateName}'
          }
        : {
            name: customDomain
            bindingType: 'Disabled'
          }
    ]
  : []

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'mcpmaster-logs'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    // Teto diário: uma enxurrada de requisições não pode inflar a conta pelos logs.
    workspaceCapping: { dailyQuotaGb: json('0.5') }
  }
}

// Baseado no workspace: a telemetria da API fica no mesmo Log Analytics dos logs do ambiente.
resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'mcpmaster-ai'
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
  }
}

// As tabelas do Application Insights guardam 90 dias por padrão, mesmo com o workspace em 30.
var appInsightsTables = [
  'AppRequests'
  'AppDependencies'
  'AppTraces'
  'AppExceptions'
  'AppMetrics'
  'AppPerformanceCounters'
  'AppAvailabilityResults'
  'AppBrowserTimings'
  'AppEvents'
  'AppPageViews'
  'AppSystemEvents'
  'AppGenAIContent'
]

@batchSize(1)
resource appInsightsRetention 'Microsoft.OperationalInsights/workspaces/tables@2022-10-01' = [for table in appInsightsTables: {
  parent: logs
  name: table
  properties: {
    retentionInDays: 30
    totalRetentionInDays: 30
  }
}]

// Consumption: sem perfil de workload dedicado.
resource env 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'mcpmaster-env'
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

// Conhecido antes de a app existir: o redirect URI do Easy Auth depende dele.
var apiFqdn = '${apiAppName}.${env.properties.defaultDomain}'

// Identidade com que a app puxa a imagem do registry compartilhado (sem usuário admin). O AcrPull no registry é dado
// uma vez pelo infra/registry-access.ps1 (exige Owner; o CD só tem Contributor neste resource group).
resource pullIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'mcpmaster-registry-pull'
  location: location
  tags: tags
}

resource api 'Microsoft.App/containerApps@2024-03-01' = if (deployApp) {
  name: apiAppName
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${pullIdentity.id}': {} }
  }
  properties: {
    managedEnvironmentId: env.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
        customDomains: customDomains
      }
      registries: [
        {
          server: '${registryName}${environment().suffixes.acrLoginServer}'
          identity: pullIdentity.id
        }
      ]
      secrets: [
        { name: 'db-connection', value: dbConnection }
        { name: 'appinsights-connection', value: appInsights.properties.ConnectionString }
        { name: 'microsoft-provider-authentication-secret', value: authClientSecret }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ConnectionStrings__Database', secretRef: 'db-connection' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', secretRef: 'appinsights-connection' }
            // Quem decide o acesso é o AccessGuardMiddleware: só a sessão Easy Auth do dono entra no painel e na API.
            { name: 'Auth__Enabled', value: 'true' }
            { name: 'Auth__OwnerObjectId', value: ownerObjectId }
          ]
        }
      ]
      // Uma réplica no máximo: as migrations rodam na subida da API.
      // minReplicas 0 + regra cron: a réplica fica ligada das 07:00 às 00:00 (America/Sao_Paulo) e escala a zero
      // fora da janela (com atraso de ~5 min do cooldown). A regra http é explícita porque, com regras
      // customizadas, a regra http padrão deixa de existir: sem ela, uma requisição de madrugada não acordaria a réplica.
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'horario-ativo'
            custom: {
              type: 'cron'
              metadata: {
                timezone: 'America/Sao_Paulo'
                start: '0 7 * * *'
                end: '0 0 * * *'
                desiredReplicas: '1'
              }
            }
          }
          {
            name: 'http'
            http: { metadata: { concurrentRequests: '10' } }
          }
        ]
      }
    }
  }
}

// Easy Auth: faz o login e injeta X-MS-CLIENT-PRINCIPAL-ID (sobrescrevendo o que vier de fora), mas deixa passar
// anônimo: /api/health (CD) e /mcp/* (token próprio) precisam responder sem sessão. O resto é barrado pela API.
resource apiAuth 'Microsoft.App/containerApps/authConfigs@2024-03-01' = if (deployApp) {
  parent: api
  name: 'current'
  properties: {
    platform: { enabled: true }
    globalValidation: {
      unauthenticatedClientAction: 'AllowAnonymous'
      // O token MCP viaja em Authorization: Bearer mcpm_...; o Easy Auth não deve tentar validá-lo como JWT.
      excludedPaths: [
        '/mcp/*'
        '/api/health'
      ]
    }
    identityProviders: {
      azureActiveDirectory: {
        enabled: true
        registration: {
          clientId: authClientId
          clientSecretSettingName: 'microsoft-provider-authentication-secret'
          openIdIssuer: '${environment().authentication.loginEndpoint}${tenant().tenantId}/v2.0'
        }
        validation: {
          defaultAuthorizationPolicy: {
            allowedPrincipals: {
              identities: [ ownerObjectId ]
            }
          }
        }
      }
    }
  }
}

// Validação por CNAME: o registro CNAME precisa apontar direto para apiFqdn (sem proxy intermediário).
resource managedCertificate 'Microsoft.App/managedEnvironments/managedCertificates@2024-03-01' = if (deployApp && hasCustomDomain) {
  parent: env
  name: managedCertificateName
  location: location
  tags: tags
  properties: {
    subjectName: customDomain
    domainControlValidation: 'CNAME'
  }
  // O hostname precisa estar na app antes da emissão.
  dependsOn: [ api ]
}

output apiFqdn string = apiFqdn
output customDomainVerificationId string = env.properties.customDomainConfiguration.customDomainVerificationId
