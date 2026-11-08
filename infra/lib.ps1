# Funções do infra/bootstrap.ps1 (dot-source: . "$PSScriptRoot\lib.ps1"). Compatível com o Windows PowerShell 5.1.
# Nenhuma função imprime segredo; os segredos vão por arquivo temporário (az) ou pela entrada padrão (gh).

function Invoke-Native([string]$Name, [object[]]$Arguments) {
    # Roda um executável (az, gh), confere o exit code e devolve a saída (texto) sem espaços nas pontas. Vale o exit
    # code, não o stderr: no Windows PowerShell, com ErrorActionPreference Stop, um aviso no stderr (ex.: "A new Bicep
    # release is available") interromperia o script. O stderr continua visível.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = & $Name @Arguments 2>&1 }
    finally { $ErrorActionPreference = $previous }
    $exitCode = $LASTEXITCODE
    $stdout = @()
    foreach ($line in $output) {
        if ($line -is [System.Management.Automation.ErrorRecord]) { Write-Host "$line" }
        else { $stdout += $line }
    }
    if ($exitCode -ne 0) { throw "$Name $($Arguments -join ' ') falhou (exit $exitCode)" }
    return ($stdout -join "`n").Trim()
}

function Invoke-Az { return Invoke-Native 'az' $args }

function Invoke-Gh { return Invoke-Native 'gh' $args }

function Test-Native([string]$Name, [object[]]$Arguments) {
    # Só leitura: $true se o comando terminou com exit 0 (ex.: o recurso existe). Saída e stderr descartados.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $Name @Arguments 2>&1 | Out-Null }
    finally { $ErrorActionPreference = $previous }
    return ($LASTEXITCODE -eq 0)
}

function Invoke-WithTempFile([string]$Content, [scriptblock]$Command) {
    # JSON por arquivo: o Windows tira as aspas de argumentos, e segredos não vão para a linha de comando.
    $file = Join-Path ([System.IO.Path]::GetTempPath()) "mcpmaster-$([guid]::NewGuid()).json"
    try {
        # Sem BOM: o Set-Content -Encoding UTF8 do Windows PowerShell grava um.
        [System.IO.File]::WriteAllText($file, $Content)
        return & $Command $file
    }
    finally { Remove-Item $file -ErrorAction SilentlyContinue }
}

function Invoke-Deployment([string]$ResourceGroup, [string]$Name, [string]$Template, [hashtable]$Parameters) {
    $content = @{
        '$schema'      = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
        contentVersion = '1.0.0.0'
        parameters     = @{}
    }
    foreach ($key in $Parameters.Keys) { $content.parameters[$key] = @{ value = $Parameters[$key] } }
    $json = Invoke-WithTempFile ($content | ConvertTo-Json -Depth 5) {
        param($f)
        Invoke-Az deployment group create -g $ResourceGroup -n $Name -f $Template -p "@$f" --query properties.outputs -o json
    }
    return $json | ConvertFrom-Json
}

function Set-GitHubSecret([string]$Repository, [string]$Environment, [string]$Name, [string]$Value) {
    # O valor vai pela entrada padrão do gh (que tira a quebra de linha final), nunca pela linha de comando.
    if (-not $Value) { throw "Valor vazio para o secret $Name." }
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $Value | & gh secret set $Name -R $Repository --env $Environment 2>&1 | ForEach-Object { Write-Host "$_" } }
    finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) { throw "gh secret set $Name falhou (exit $LASTEXITCODE)" }
}

# --- Funções puras (testadas em infra/tests/lib.Tests.ps1) ------------------------------------------------------

function New-DbConnectionString([string]$HostName, [string]$Database, [string]$Username, [string]$Password) {
    # Npgsql. O Flexible Server exige TLS (require_secure_transport).
    foreach ($pair in @(@('HostName', $HostName), @('Database', $Database), @('Username', $Username), @('Password', $Password))) {
        if (-not $pair[1]) { throw "New-DbConnectionString: $($pair[0]) vazio." }
    }
    # ";" ou "=" na senha quebrariam o formato chave=valor; a senha gerada pelo Cutout é alfanumérica.
    if ($Password -match '[;=]') { throw 'New-DbConnectionString: a senha contém ";" ou "=", não suportado sem aspas.' }
    return "Host=$HostName;Port=5432;Database=$Database;Username=$Username;Password=$Password;Ssl Mode=Require"
}

function Get-OidcSubject([string]$Repository, [string]$Environment) {
    # Subject do token do GitHub Actions num job com "environment:": só esse environment do repositório entra no Azure.
    if ($Repository -notmatch '^[^/\s]+/[^/\s]+$') { throw "Repositório inválido: '$Repository' (use dono/nome)." }
    if (-not $Environment) { throw 'Environment vazio.' }
    return "repo:${Repository}:environment:$Environment"
}

function Get-EasyAuthRedirectUri([string]$Fqdn) {
    if (-not $Fqdn -or $Fqdn -match '[/:\s]') { throw "FQDN inválido: '$Fqdn'." }
    return "https://$Fqdn/.auth/login/aad/callback"
}
