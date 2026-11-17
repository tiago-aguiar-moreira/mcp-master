<#
.SYNOPSIS
    Dá ao MCP Master acesso ao Container Registry compartilhado (registry-shared-rg). Idempotente.

.DESCRIPTION
    Faz só o que exige Owner (atribuir papéis) e o gh; o resto é do .github/workflows/cd.yml. Chamado pelo
    infra/bootstrap.ps1; também roda sozinho. Cria ou confere:
      1. A identidade mcpmaster-registry-pull no mcpmaster-rg (a mesma que o infra/main.bicep declara), com AcrPull no
         registry: a Container App puxa a imagem com ela, sem usuário admin.
      2. Na identidade do CD (app registration mcpmaster-github): AcrPush (publicar a imagem) e Reader (o az acr resolve o
         registry pelo nome) no registry. Nada fora dele: o CD continua só com Contributor no mcpmaster-rg.
      3. A variable ACR_NAME do GitHub, lida pelo cd.yml.
    O registry vem da saída do deployment shared-registry (infra/shared-registry/ do repositório do Cutout).

    Pré-requisitos: az login com Owner; gh auth login com admin no repositório; a identidade do CD já criada pelo
    infra/bootstrap.ps1.

.EXAMPLE
    .\infra\registry-access.ps1 -WhatIf
.EXAMPLE
    .\infra\registry-access.ps1
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [string]$Repository = 'tiago-aguiar-moreira/mcp-master',
    [string]$Location = 'centralus',
    [string]$ResourceGroup = 'mcpmaster-rg',
    [string]$SharedRegistryResourceGroup = 'registry-shared-rg',
    [string]$PullIdentityName = 'mcpmaster-registry-pull',
    [string]$GitHubAppName = 'mcpmaster-github'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib.ps1')

function Grant-Role([string]$PrincipalId, [string]$Role, [string]$Scope) {
    # Uma identidade recém-criada leva alguns segundos para aparecer no RBAC.
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        try {
            $found = Invoke-Az role assignment list --assignee $PrincipalId --role $Role --scope $Scope --query '[0].id' -o tsv
            if (-not $found) {
                Invoke-Az role assignment create --assignee-object-id $PrincipalId --assignee-principal-type ServicePrincipal --role $Role --scope $Scope -o none | Out-Null
            }
            return
        }
        catch { Start-Sleep -Seconds 10 }
    }
    throw "Não foi possível atribuir $Role em $Scope."
}

$registryName = Invoke-Az deployment group show -g $SharedRegistryResourceGroup -n shared-registry --query properties.outputs.registryName.value -o tsv
if (-not $registryName) { throw "Nenhum registry compartilhado em $SharedRegistryResourceGroup (rode infra/shared-registry/deploy.ps1 no repositório do Cutout)." }
$registryScope = Invoke-Az acr show -n $registryName -g $SharedRegistryResourceGroup --query id -o tsv
$cdAppId = Invoke-Az ad app list --display-name $GitHubAppName --query '[0].appId' -o tsv
if (-not $cdAppId) { throw "A app registration $GitHubAppName não existe: rode o infra/bootstrap.ps1." }
$cdSpId = Invoke-Az ad sp list --filter "appId eq '$cdAppId'" --query '[0].id' -o tsv
if (-not $cdSpId) { throw "O service principal de $GitHubAppName não existe: rode o infra/bootstrap.ps1." }

Write-Host "Registry compartilhado $registryName ($SharedRegistryResourceGroup)"
Write-Host "  1. identidade $PullIdentityName ($ResourceGroup): AcrPull"
Write-Host "  2. CD $GitHubAppName`: AcrPush e Reader"
Write-Host "  3. GitHub $Repository`: variable ACR_NAME=$registryName"
if (-not $PSCmdlet.ShouldProcess("$registryName / $Repository", 'dar acesso ao registry compartilhado')) {
    Write-Host 'Nada foi alterado.'
    return
}

Write-Host "==> 1. Identidade $PullIdentityName"
# PUT idempotente: com a identidade já criada pelo Bicep, só confere; o principal não muda.
$pullPrincipalId = Invoke-Az identity create -g $ResourceGroup -n $PullIdentityName -l $Location --tags application=mcpmaster --query principalId -o tsv
Grant-Role $pullPrincipalId 'AcrPull' $registryScope
Write-Host 'AcrPull conferido.'

Write-Host "==> 2. CD ($GitHubAppName)"
Grant-Role $cdSpId 'AcrPush' $registryScope
Grant-Role $cdSpId 'Reader' $registryScope
Write-Host 'AcrPush e Reader conferidos.'

Write-Host '==> 3. GitHub'
Invoke-Gh variable set ACR_NAME -R $Repository --body $registryName | Out-Null
Write-Host "ACR_NAME=$registryName gravada."
