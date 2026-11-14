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
    finally { Remove-Item $file -ErrorAction SilentlyContinue -WhatIf:$false }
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
    # O Windows PowerShell escreve na entrada padrão de executáveis com o [Console]::InputEncoding: num terminal em que
    # ele é UTF-8 com BOM, o BOM entra no começo do secret (no Sales Pulse, o Npgsql recusou "﻿Host"). Fixa UTF-8
    # sem BOM (também no $OutputEncoding) durante o envio e restaura depois.
    if (-not $Value) { throw "Valor vazio para o secret $Name." }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    $previous = $ErrorActionPreference
    $previousOutput = $OutputEncoding
    $previousInput = $null
    try { $previousInput = [Console]::InputEncoding; [Console]::InputEncoding = $utf8 } catch { $previousInput = $null }
    $ErrorActionPreference = 'Continue'
    try {
        $OutputEncoding = $utf8
        $Value | & gh secret set $Name -R $Repository --env $Environment 2>&1 | ForEach-Object { Write-Host "$_" }
    }
    finally {
        $ErrorActionPreference = $previous
        $OutputEncoding = $previousOutput
        if ($previousInput) { try { [Console]::InputEncoding = $previousInput } catch { } }
    }
    if ($LASTEXITCODE -ne 0) { throw "gh secret set $Name falhou (exit $LASTEXITCODE)" }
}

function Invoke-Psql([string]$Psql, [string]$HostName, [string]$Database, [string]$User, [string]$Password, [string]$Sql,
    [hashtable]$Environment = @{}) {
    # Roda SQL no Postgres compartilhado como $User. A senha vai por PGPASSWORD e o SQL por arquivo temporário: nada de
    # segredo na linha de comando. Segredos usados pelo SQL entram por variável de ambiente (\getenv no psql 15+).
    $vars = @{ PGPASSWORD = $Password; PGSSLMODE = 'require' } + $Environment
    $saved = @{}
    foreach ($name in $vars.Keys) { $saved[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $vars[$name]) }
    $file = Join-Path ([System.IO.Path]::GetTempPath()) "mcpmaster-$([guid]::NewGuid()).sql"
    try {
        [System.IO.File]::WriteAllText($file, $Sql)
        return Invoke-Native $Psql @('-X', '-q', '-At', '-v', 'ON_ERROR_STOP=1', '-h', $HostName, '-U', $User, '-d', $Database, '-f', $file)
    }
    finally {
        Remove-Item $file -ErrorAction SilentlyContinue -WhatIf:$false
        foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    }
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

function Get-OidcSubject([string]$Repository, [string]$Environment, [string]$OwnerId = '', [string]$RepositoryId = '') {
    # Subject do token do GitHub Actions num job com "environment:": só esse environment do repositório entra no Azure.
    # Repositórios novos do GitHub emitem o subject com os IDs imutáveis do dono e do repositório
    # (repo:dono@123/nome@456:environment:x; use_immutable_subject em actions/oidc/customization/sub); com os IDs
    # informados, é esse o formato devolvido.
    if ($Repository -notmatch '^[^/\s]+/[^/\s]+$') { throw "Repositório inválido: '$Repository' (use dono/nome)." }
    if (-not $Environment) { throw 'Environment vazio.' }
    if (-not $OwnerId -and -not $RepositoryId) { return "repo:${Repository}:environment:$Environment" }
    if ($OwnerId -notmatch '^\d+$' -or $RepositoryId -notmatch '^\d+$') { throw 'IDs do dono e do repositório devem ser numéricos.' }
    $owner, $name = $Repository -split '/', 2
    return "repo:${owner}@${OwnerId}/${name}@${RepositoryId}:environment:$Environment"
}

function Assert-PostgresIdentifier([string]$Name) {
    # Nomes de banco e de role entram no SQL entre aspas duplas: só minúsculas, dígitos e "_", como os do projeto.
    if ($Name -cnotmatch '^[a-z_][a-z0-9_]{0,62}$') { throw "Identificador Postgres inválido: '$Name'." }
    return $Name
}

function New-DatabasePassword {
    # Senha do usuário da aplicação: 32 caracteres alfanuméricos do gerador criptográfico. Sem ";" ou "=", que
    # quebrariam a connection string (New-DbConnectionString), e sem símbolos que exijam escape no SQL.
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) }
    finally { $rng.Dispose() }
    # 256 não é múltiplo de 62: o viés de módulo é pequeno e irrelevante para 32 caracteres (~190 bits).
    return -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
}

function Get-DatabaseUserSql([string]$Database, [string]$User, [ValidateSet('create', 'rotate', 'keep')][string]$Password) {
    # SQL do usuário da aplicação, rodado como administrador do servidor no próprio banco. Idempotente.
    # - create/rotate: a senha vem da variável de ambiente MCPMASTER_DB_PASSWORD (\getenv), nunca do texto do SQL.
    # - O administrador vira membro do usuário (SET e INHERIT): no PG 16+ é preciso SET para transferir a posse, e o
    #   INHERIT mantém o acesso do administrador às tabelas para consultas manuais.
    # - O usuário vira dono do banco e de tudo no schema public: a aplicação aplica as migrations na subida.
    # - No Azure, o schema public é do azure_pg_admin (não do dono do banco): o usuário recebe USAGE e CREATE nele,
    #   o que as migrations e a transferência de posse das tabelas exigem. O dono do schema não muda.
    # - Só este banco é tocado: o PUBLIC perde o CONNECT nele; os outros bancos do servidor não são alterados.
    $db = Assert-PostgresIdentifier $Database
    $role = Assert-PostgresIdentifier $User
    $lines = @()
    if ($Password -ne 'keep') {
        $lines += '\getenv app_password MCPMASTER_DB_PASSWORD'
        if ($Password -eq 'create') { $lines += "CREATE ROLE `"$role`" LOGIN PASSWORD :'app_password';" }
        else { $lines += "ALTER ROLE `"$role`" WITH LOGIN PASSWORD :'app_password';" }
    }
    $lines += "GRANT `"$role`" TO CURRENT_USER WITH INHERIT TRUE, SET TRUE;"
    $lines += "ALTER DATABASE `"$db`" OWNER TO `"$role`";"
    $lines += "REVOKE ALL ON DATABASE `"$db`" FROM PUBLIC;"
    $lines += "GRANT USAGE, CREATE ON SCHEMA public TO `"$role`";"
    $lines += @"
DO `$`$
DECLARE r record;
BEGIN
  FOR r IN
    SELECT c.relname, c.relkind FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
      AND c.relowner <> '$role'::regrole
      -- Sequência de coluna identity/serial muda de dono junto com a tabela.
      AND NOT (c.relkind = 'S' AND EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = c.oid AND d.deptype IN ('a', 'i')))
  LOOP
    EXECUTE format('ALTER %s public.%I OWNER TO %I',
      CASE r.relkind WHEN 'v' THEN 'VIEW' WHEN 'm' THEN 'MATERIALIZED VIEW' WHEN 'f' THEN 'FOREIGN TABLE'
                     WHEN 'S' THEN 'SEQUENCE' ELSE 'TABLE' END,
      r.relname, '$role');
  END LOOP;
END
`$`$;
"@
    return ($lines -join "`n") + "`n"
}

function Get-EasyAuthRedirectUri([string]$Fqdn) {
    if (-not $Fqdn -or $Fqdn -match '[/:\s]') { throw "FQDN inválido: '$Fqdn'." }
    return "https://$Fqdn/.auth/login/aad/callback"
}
