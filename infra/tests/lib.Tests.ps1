# Testes das funções puras do infra/lib.ps1 (Pester 3.4 do Windows PowerShell 5.1 ou Pester 4; o CI instala o 4). Não chamam az nem gh.
#   powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-Pester -Path infra/tests"

. (Join-Path (Split-Path -Parent $PSScriptRoot) 'lib.ps1')

Describe 'New-DbConnectionString' {
    It 'monta a connection string do Npgsql com TLS obrigatório' {
        New-DbConnectionString 'shared-pg.postgres.database.azure.com' 'mcpmaster' 'sharedadmin' 'Abc123' |
            Should Be 'Host=shared-pg.postgres.database.azure.com;Port=5432;Database=mcpmaster;Username=sharedadmin;Password=Abc123;Ssl Mode=Require'
    }
    It 'recusa campo vazio' {
        { New-DbConnectionString 'h' 'mcpmaster' 'u' '' } | Should Throw
        { New-DbConnectionString '' 'mcpmaster' 'u' 'p' } | Should Throw
    }
    It 'recusa senha com separador do formato chave=valor' {
        { New-DbConnectionString 'h' 'd' 'u' 'a;b' } | Should Throw
        { New-DbConnectionString 'h' 'd' 'u' 'a=b' } | Should Throw
    }
}

Describe 'Get-OidcSubject' {
    It 'restringe ao environment do repositório' {
        Get-OidcSubject 'tiago-aguiar-moreira/mcp-master' 'production' | Should Be 'repo:tiago-aguiar-moreira/mcp-master:environment:production'
    }
    It 'recusa repositório sem dono' {
        { Get-OidcSubject 'mcp-master' 'production' } | Should Throw
    }
}

Describe 'Get-EasyAuthRedirectUri' {
    It 'aponta para o callback do Easy Auth' {
        Get-EasyAuthRedirectUri 'mcpmaster-api.x.centralus.azurecontainerapps.io' | Should Be 'https://mcpmaster-api.x.centralus.azurecontainerapps.io/.auth/login/aad/callback'
    }
    It 'recusa URL no lugar do FQDN' {
        { Get-EasyAuthRedirectUri 'https://host' } | Should Throw
        { Get-EasyAuthRedirectUri '' } | Should Throw
    }
}
