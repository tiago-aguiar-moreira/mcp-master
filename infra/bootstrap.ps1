<#
.SYNOPSIS
    Prepara, uma vez, o Azure e o GitHub para o deploy automático do MCP Master (.github/workflows/cd.yml). Idempotente.

.DESCRIPTION
    Faz só o que exige uma conta de administrador (Entra e assinatura); o resto é do GitHub Actions, a cada push na main.
    Cria ou confere, nesta ordem:
      0. O banco mcpmaster no Postgres compartilhado (database-shared-rg), pelo infra/database.bicep (deployment
         mcpmaster-database), e o usuário próprio da aplicação (mcpmaster_app, por psql): dono do banco e das
         tabelas, sem acesso aos bancos das outras aplicações. O servidor continua sendo do Cutout e não é alterado.
         A senha do usuário é gerada só quando ele é criado ou com -RotateDatabasePassword; rodar de novo sem o
         parâmetro mantém a senha e o DB_CONNECTION.
      1. O resource group mcpmaster-rg.
      2. O núcleo do infra/main.bicep (deployApp=false: logs, ambiente, identidade de pull), que fixa o FQDN da API
         (mcpmaster-api.<defaultDomain do ambiente>).
      3. A app registration do Easy Auth (mcpmaster-easyauth): redirect https://<fqdn>/.auth/login/aad/callback,
         emissão de ID token, service principal e client secret (gerado só se o GitHub ainda não o tem, ou com
         -RotateAuthSecret; vai direto para o secret AUTH_CLIENT_SECRET, sem passar por arquivo).
      4. A identidade do CD (mcpmaster-github): service principal, federated credential para
         repo:<Repository>:environment:production e o papel Contributor só no mcpmaster-rg. Em seguida, o acesso ao
         Container Registry compartilhado (infra/registry-access.ps1): AcrPull da identidade mcpmaster-registry-pull,
         AcrPush e Reader do CD e a variable ACR_NAME.
      5. O GitHub (gh): environment production restrito à branch main; variables AZURE_CLIENT_ID, AZURE_TENANT_ID,
         AZURE_SUBSCRIPTION_ID, RESOURCE_GROUP, AUTH_CLIENT_ID, OWNER_OBJECT_ID; secrets do environment DB_CONNECTION
         (usuário mcpmaster_app; gravado só com senha nova) e AUTH_CLIENT_SECRET.

    Nenhum segredo é impresso nem gravado em arquivo versionado. A senha do administrador do Postgres compartilhado
    vem dos segredos locais do Cutout (sharedPostgresPassword em cutout\infra\.deploy.local.json) e só é usada aqui,
    para criar o banco e o usuário: a aplicação conecta com o próprio usuário.

    Pré-requisitos: az login com uma conta que pode criar app registrations e atribuir papéis na assinatura (Owner);
    gh auth login com admin no repositório; o servidor compartilhado (deployment shared-database do Cutout); psql 15+
    (-PsqlPath) e o IP desta máquina liberado no firewall do servidor (regra dev-tiago-casa).

.EXAMPLE
    .\infra\bootstrap.ps1 -PsqlPath 'S:\tools\pgsql-17\bin\psql.exe' -WhatIf
.EXAMPLE
    .\infra\bootstrap.ps1 -PsqlPath 'S:\tools\pgsql-17\bin\psql.exe'
.EXAMPLE
    .\infra\bootstrap.ps1 -PsqlPath 'S:\tools\pgsql-17\bin\psql.exe' -RotateDatabasePassword
    Troca a senha do mcpmaster_app e grava o DB_CONNECTION novo. A API só volta a conectar depois do próximo deploy
    (gh workflow run cd.yml): rode o deploy logo em seguida.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [string]$Repository = 'tiago-aguiar-moreira/mcp-master',
    [string]$Location = 'centralus',
    [string]$ResourceGroup = 'mcpmaster-rg',
    [string]$SharedDatabaseResourceGroup = 'database-shared-rg',
    [string]$DatabaseName = 'mcpmaster',
    [string]$DatabaseUser = 'mcpmaster_app',
    [string]$PsqlPath = 'psql',
    [switch]$RotateDatabasePassword,
    # Domínio próprio (CNAME e TXT asuid já no DNS). Vai para a variable CUSTOM_DOMAIN do cd.yml e para o redirect do
    # Easy Auth. Tem padrão: rodar sem ele não pode tirar o domínio do login.
    [string]$CustomDomain = 'mcpmaster.tiagoaguiardev.com.br',
    [string]$CutoutSecretsPath = '',
    [string]$EasyAuthAppName = 'mcpmaster-easyauth',
    [string]$GitHubAppName = 'mcpmaster-github',
    [string]$Environment = 'production',
    [string]$Branch = 'main',
    [switch]$RotateAuthSecret
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib.ps1')
$mainBicep = Join-Path $PSScriptRoot 'main.bicep'
$databaseBicep = Join-Path $PSScriptRoot 'database.bicep'
if (-not $CutoutSecretsPath) {
    $CutoutSecretsPath = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'cutout\infra\.deploy.local.json'
}

# --- Leitura (também no -WhatIf): nada é alterado aqui -----------------------------------------------------------

if (-not (Test-Native 'gh' @('auth', 'status'))) { throw 'gh não autenticado: rode gh auth login.' }
Invoke-Gh repo view $Repository --json name -q .name | Out-Null
# O token OIDC deste repositório traz os IDs imutáveis do dono e do repositório no subject.
# Duas consultas simples: o Windows PowerShell tira as aspas internas de argumentos de executáveis.
$repositoryIds = @((Invoke-Gh api "repos/$Repository" -q .owner.id), (Invoke-Gh api "repos/$Repository" -q .id))

$subscription = Invoke-Az account show --query id -o tsv
$tenant = Invoke-Az account show --query tenantId -o tsv
$ownerObjectId = Invoke-Az ad signed-in-user show --query id -o tsv
$groupScope = "/subscriptions/$subscription/resourceGroups/$ResourceGroup"
$subject = Get-OidcSubject $Repository $Environment $repositoryIds[0] $repositoryIds[1]

if (-not (Test-Path $CutoutSecretsPath)) { throw "Segredos locais do Cutout não encontrados em $CutoutSecretsPath (use -CutoutSecretsPath)." }
$cutoutSecrets = Get-Content $CutoutSecretsPath -Raw | ConvertFrom-Json
if (-not $cutoutSecrets.PSObject.Properties['sharedPostgresPassword']) { throw "sharedPostgresPassword ausente em $CutoutSecretsPath." }

$sharedDb = Invoke-Az deployment group show -g $SharedDatabaseResourceGroup -n shared-database `
    --query '{server: properties.outputs.serverName.value, fqdn: properties.outputs.fqdn.value, login: properties.outputs.administratorLogin.value}' -o json | ConvertFrom-Json
if (-not $sharedDb.fqdn) { throw "Deployment shared-database sem a saída fqdn em $SharedDatabaseResourceGroup." }
$databaseExists = Test-Native 'az' @('postgres', 'flexible-server', 'db', 'show', '-g', $SharedDatabaseResourceGroup, '-s', $sharedDb.server, '-n', $DatabaseName, '-o', 'none')

if (-not (Test-Native $PsqlPath @('--version'))) { throw "psql não encontrado em '$PsqlPath' (use -PsqlPath)." }
$adminPassword = $cutoutSecrets.sharedPostgresPassword
$roleCount = Invoke-Psql $PsqlPath $sharedDb.fqdn 'postgres' $sharedDb.login $adminPassword `
    "SELECT count(*) FROM pg_roles WHERE rolname = '$(Assert-PostgresIdentifier $DatabaseUser)';"
$userExists = $roleCount -eq '1'
$passwordMode = if (-not $userExists) { 'create' } elseif ($RotateDatabasePassword) { 'rotate' } else { 'keep' }
$passwordPlan = @{ create = 'criar, com senha nova'; rotate = 'existe; trocar a senha'; keep = 'existe; senha mantida' }[$passwordMode]

$groupExists = (Invoke-Az group exists -n $ResourceGroup) -eq 'true'
$currentFqdn = $null
if ($groupExists) {
    $domain = $null
    try { $domain = Invoke-Az resource show -g $ResourceGroup -n mcpmaster-env --resource-type Microsoft.App/managedEnvironments --query properties.defaultDomain -o tsv }
    catch { $domain = $null }
    if ($domain) { $currentFqdn = "mcpmaster-api.$domain" }
}
$easyAuthAppId = Invoke-Az ad app list --display-name $EasyAuthAppName --query '[0].appId' -o tsv
$cdAppId = Invoke-Az ad app list --display-name $GitHubAppName --query '[0].appId' -o tsv
$environmentExists = Test-Native 'gh' @('api', "repos/$Repository/environments/$Environment")
$hasAuthSecret = $false
if ($environmentExists) {
    $names = Invoke-Gh secret list -R $Repository --env $Environment --json name -q '.[].name'
    $hasAuthSecret = @($names -split "`n") -contains 'AUTH_CLIENT_SECRET'
}

function Show-State([bool]$exists) { if ($exists) { 'existe, conferir' } else { 'criar' } }

Write-Host "Assinatura $subscription, tenant $tenant, dono (OWNER_OBJECT_ID) $ownerObjectId"
Write-Host "  0. banco              $DatabaseName em $($sharedDb.server) ($SharedDatabaseResourceGroup): $(Show-State $databaseExists)"
Write-Host "                        usuário ${DatabaseUser}: $passwordPlan; dono do banco e das tabelas"
Write-Host "  1. resource group     $ResourceGroup ($Location): $(Show-State $groupExists)"
Write-Host "  2. núcleo (Bicep)     mcpmaster-logs, mcpmaster-env, identidade de pull; FQDN da API: $(if ($currentFqdn) { $currentFqdn } else { '(conhecido depois do núcleo)' })"
Write-Host "  3. Easy Auth          app registration $EasyAuthAppName ($(Show-State ([bool]$easyAuthAppId))), redirect /.auth/login/aad/callback"
Write-Host "                        client secret: $(if ($RotateAuthSecret -or -not $hasAuthSecret) { 'gerar e gravar em AUTH_CLIENT_SECRET' } else { 'mantido (já está no GitHub)' })"
Write-Host "  4. identidade do CD   app registration $GitHubAppName ($(Show-State ([bool]$cdAppId))), federated credential $subject"
Write-Host "                        papel Contributor em $groupScope"
Write-Host "                        registry compartilhado (infra/registry-access.ps1): AcrPull da identidade de pull, AcrPush e Reader do CD, variable ACR_NAME"
Write-Host "  5. GitHub $Repository"
Write-Host "                        environment $Environment ($(Show-State $environmentExists)), só a branch $Branch"
Write-Host "                        variables AZURE_CLIENT_ID, AZURE_TENANT_ID, AZURE_SUBSCRIPTION_ID, RESOURCE_GROUP=$ResourceGroup, AUTH_CLIENT_ID, OWNER_OBJECT_ID$(if ($CustomDomain) { ", CUSTOM_DOMAIN=$CustomDomain" })"
$dbConnectionPlan = if ($passwordMode -eq 'keep') { 'mantido (a senha do usuário não muda)' } else { "gravar (banco $DatabaseName, usuário $DatabaseUser)" }
Write-Host "                        secret DB_CONNECTION: $dbConnectionPlan"
Write-Host "                        secret AUTH_CLIENT_SECRET: $(if ($RotateAuthSecret -or -not $hasAuthSecret) { 'gerar' } else { 'mantido' })"

if (-not $PSCmdlet.ShouldProcess("$ResourceGroup / $Repository", 'criar ou conferir a infraestrutura e a configuração do deploy')) {
    Write-Host 'Nada foi alterado.'
    return
}

# --- 0. Banco e usuário no servidor compartilhado ----------------------------------------------------------------
# Deploy incremental: só o banco é declarado; o servidor e os outros bancos ficam como estão.
Write-Host "==> 0. Banco $DatabaseName em $($sharedDb.server)"
Invoke-Deployment $SharedDatabaseResourceGroup 'mcpmaster-database' $databaseBicep @{ serverName = $sharedDb.server; databaseName = $DatabaseName } | Out-Null

Write-Host "==> 0. Usuário $DatabaseUser ($passwordPlan)"
$newDbPassword = $null
$sqlEnvironment = @{}
if ($passwordMode -ne 'keep') {
    $newDbPassword = New-DatabasePassword
    $sqlEnvironment['MCPMASTER_DB_PASSWORD'] = $newDbPassword
}
Invoke-Psql $PsqlPath $sharedDb.fqdn $DatabaseName $sharedDb.login $adminPassword `
    (Get-DatabaseUserSql $DatabaseName $DatabaseUser $passwordMode) $sqlEnvironment | Out-Null
$sqlEnvironment = $null
Write-Host "$DatabaseUser é dono de $DatabaseName e das tabelas."

# --- 1. Resource group ------------------------------------------------------------------------------------------
Write-Host "==> 1. Resource group $ResourceGroup"
Invoke-Az group create -n $ResourceGroup -l $Location --tags application=mcpmaster -o none | Out-Null

# --- 2. Núcleo ---------------------------------------------------------------------------------------------------
Write-Host '==> 2. Núcleo (logs, ambiente, identidade de pull)'
$core = Invoke-Deployment $ResourceGroup 'mcpmaster-core' $mainBicep @{ location = $Location; deployApp = $false }
$apiFqdn = $core.apiFqdn.value
Write-Host "FQDN da API: $apiFqdn"

# --- 3. Easy Auth ------------------------------------------------------------------------------------------------
Write-Host "==> 3. App registration do Easy Auth ($EasyAuthAppName)"
if (-not $easyAuthAppId) {
    $easyAuthAppId = Invoke-Az ad app create --display-name $EasyAuthAppName --sign-in-audience AzureADMyOrg --enable-id-token-issuance true --query appId -o tsv
    Write-Host "Criada: $easyAuthAppId"
}
# O login volta para o mesmo endereço em que começou: o padrão (*.azurecontainerapps.io) e o domínio próprio.
$redirectUris = @(Get-EasyAuthRedirectUri $apiFqdn)
if ($CustomDomain) { $redirectUris += Get-EasyAuthRedirectUri $CustomDomain }
Invoke-Az ad app update --id $easyAuthAppId --web-redirect-uris @redirectUris --enable-id-token-issuance true | Out-Null
Write-Host "Redirects do Easy Auth: $($redirectUris -join ', ')"
$easyAuthSp = Invoke-Az ad sp list --filter "appId eq '$easyAuthAppId'" --query '[0].id' -o tsv
if (-not $easyAuthSp) { Invoke-Az ad sp create --id $easyAuthAppId -o none | Out-Null }

# --- 4. Identidade do CD -----------------------------------------------------------------------------------------
Write-Host "==> 4. Identidade do CD ($GitHubAppName)"
if (-not $cdAppId) {
    $cdAppId = Invoke-Az ad app create --display-name $GitHubAppName --sign-in-audience AzureADMyOrg --query appId -o tsv
    Write-Host "Criada: $cdAppId"
}
$cdSpId = Invoke-Az ad sp list --filter "appId eq '$cdAppId'" --query '[0].id' -o tsv
if (-not $cdSpId) {
    $cdSpId = Invoke-Az ad sp create --id $cdAppId --query id -o tsv
    Write-Host "Service principal criado: $cdSpId"
}
$credentialName = "github-$Environment"
$credential = @{ name = $credentialName; issuer = 'https://token.actions.githubusercontent.com'; subject = $subject
    description = "GitHub Actions de $Repository, environment $Environment"; audiences = @('api://AzureADTokenExchange') } | ConvertTo-Json
$existingSubject = Invoke-Az ad app federated-credential list --id $cdAppId --query "[?name=='$credentialName'].subject | [0]" -o tsv
if (-not $existingSubject) {
    Invoke-WithTempFile $credential { param($f) Invoke-Az ad app federated-credential create --id $cdAppId --parameters "@$f" -o none } | Out-Null
    Write-Host 'Federated credential criada.'
}
elseif ($existingSubject -ne $subject) {
    Invoke-WithTempFile $credential { param($f) Invoke-Az ad app federated-credential update --id $cdAppId --federated-credential-id $credentialName --parameters "@$f" -o none } | Out-Null
    Write-Host "Federated credential corrigida ($existingSubject -> $subject)."
}
else { Write-Host 'Federated credential conferida.' }

# O service principal recém-criado leva alguns segundos para aparecer no RBAC.
$assigned = $null
for ($attempt = 0; $attempt -lt 12; $attempt++) {
    try {
        $assigned = Invoke-Az role assignment list --assignee $cdSpId --role Contributor --scope $groupScope --query '[0].id' -o tsv
        if (-not $assigned) {
            Invoke-Az role assignment create --assignee-object-id $cdSpId --assignee-principal-type ServicePrincipal --role Contributor --scope $groupScope -o none | Out-Null
            $assigned = 'criada'
        }
        break
    }
    catch { Start-Sleep -Seconds 10 }
}
if (-not $assigned) { throw "Não foi possível atribuir Contributor em $groupScope." }
Write-Host "Contributor em $ResourceGroup conferido."

# --- Registry compartilhado ----------------------------------------------------------------------------------------
# AcrPull da identidade de pull, AcrPush e Reader do CD no registry e a variable ACR_NAME (infra/registry-access.ps1).
Write-Host '==> Acesso ao Container Registry compartilhado'
& (Join-Path $PSScriptRoot 'registry-access.ps1') -Repository $Repository -Location $Location -ResourceGroup $ResourceGroup `
    -GitHubAppName $GitHubAppName -Confirm:$false

# --- 5. GitHub ---------------------------------------------------------------------------------------------------
Write-Host "==> 5. GitHub ($Repository)"
$environmentBody = @{ deployment_branch_policy = @{ protected_branches = $false; custom_branch_policies = $true } } | ConvertTo-Json
Invoke-WithTempFile $environmentBody { param($f) Invoke-Gh api -X PUT "repos/$Repository/environments/$Environment" --input $f } | Out-Null
$policies = Invoke-Gh api "repos/$Repository/environments/$Environment/deployment-branch-policies" -q '.branch_policies[].name'
if (@($policies -split "`n") -notcontains $Branch) {
    Invoke-Gh api -X POST "repos/$Repository/environments/$Environment/deployment-branch-policies" -f "name=$Branch" -f type=branch | Out-Null
}
Write-Host "Environment $Environment restrito à branch $Branch."

$variables = [ordered]@{
    AZURE_CLIENT_ID       = $cdAppId
    AZURE_TENANT_ID       = $tenant
    AZURE_SUBSCRIPTION_ID = $subscription
    RESOURCE_GROUP        = $ResourceGroup
    AUTH_CLIENT_ID        = $easyAuthAppId
    OWNER_OBJECT_ID       = $ownerObjectId
}
# O GitHub não aceita variable vazia: sem domínio próprio, CUSTOM_DOMAIN fica ausente e o cd.yml a trata como vazia.
if ($CustomDomain) { $variables['CUSTOM_DOMAIN'] = $CustomDomain }
foreach ($name in $variables.Keys) { Invoke-Gh variable set $name -R $Repository --body $variables[$name] | Out-Null }
Write-Host "Variables gravadas: $($variables.Keys -join ', ')."

$written = @()
if ($newDbPassword) {
    $dbConnection = New-DbConnectionString $sharedDb.fqdn $DatabaseName $DatabaseUser $newDbPassword
    Set-GitHubSecret $Repository $Environment 'DB_CONNECTION' $dbConnection
    $dbConnection = $null
    $newDbPassword = $null
    $written += "DB_CONNECTION ($DatabaseUser)"
}
if ($RotateAuthSecret -or -not $hasAuthSecret) {
    # --append: um secret antigo continua válido até expirar ou ser removido no portal.
    $authClientSecret = Invoke-Az ad app credential reset --id $easyAuthAppId --append --display-name github-cd --years 2 --query password -o tsv
    Set-GitHubSecret $Repository $Environment 'AUTH_CLIENT_SECRET' $authClientSecret
    $authClientSecret = $null
    $written += 'AUTH_CLIENT_SECRET (novo)'
}
if (-not $written) { $written = @('nenhum') }
Write-Host "Secrets gravados: $($written -join ', ')."

Write-Host ''
if ($passwordMode -eq 'rotate') {
    Write-Host "A senha do $DatabaseUser mudou: a API só volta a conectar depois do deploy. Rode agora: gh workflow run cd.yml -R $Repository --ref $Branch"
}
Write-Host "Pronto. O próximo push na $Branch implanta a API em https://$apiFqdn (cd.yml)."
Write-Host "Primeiro deploy sem push: gh workflow run cd.yml -R $Repository --ref $Branch"
