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
    It 'usa o formato com IDs imutáveis quando os IDs do dono e do repositório são informados' {
        Get-OidcSubject 'tiago-aguiar-moreira/mcp-master' 'production' '26027121' '1450569182' |
            Should Be 'repo:tiago-aguiar-moreira@26027121/mcp-master@1450569182:environment:production'
    }
    It 'recusa ID não numérico' {
        { Get-OidcSubject 'tiago-aguiar-moreira/mcp-master' 'production' 'abc' '1450569182' } | Should Throw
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

Describe 'Assert-PostgresIdentifier' {
    It 'aceita nomes do projeto' {
        Assert-PostgresIdentifier 'mcpmaster_app' | Should Be 'mcpmaster_app'
    }
    It 'recusa aspas, espaço, maiúscula e nome vazio' {
        { Assert-PostgresIdentifier 'a"b' } | Should Throw
        { Assert-PostgresIdentifier 'a b' } | Should Throw
        { Assert-PostgresIdentifier 'McpMaster' } | Should Throw
        { Assert-PostgresIdentifier '' } | Should Throw
    }
}

Describe 'New-DatabasePassword' {
    It 'gera 32 caracteres alfanuméricos (aceitos pela connection string)' {
        $password = New-DatabasePassword
        $password | Should Match '^[A-Za-z0-9]{32}$'
        { New-DbConnectionString 'h' 'd' 'u' $password } | Should Not Throw
    }
    It 'não repete a senha' {
        New-DatabasePassword | Should Not Be (New-DatabasePassword)
    }
}

Describe 'Get-DatabaseUserSql' {
    It 'create: cria o usuário com a senha da variável de ambiente, sem a senha no texto' {
        $sql = Get-DatabaseUserSql 'mcpmaster' 'mcpmaster_app' 'create'
        $sql | Should Match ([regex]::Escape('\getenv app_password MCPMASTER_DB_PASSWORD'))
        $sql | Should Match ([regex]::Escape("CREATE ROLE `"mcpmaster_app`" LOGIN PASSWORD :'app_password';"))
    }
    It 'rotate: só troca a senha' {
        $sql = Get-DatabaseUserSql 'mcpmaster' 'mcpmaster_app' 'rotate'
        $sql | Should Match ([regex]::Escape("ALTER ROLE `"mcpmaster_app`" WITH LOGIN PASSWORD :'app_password';"))
        $sql | Should Not Match 'CREATE ROLE'
    }
    It 'keep: não mexe na senha' {
        $sql = Get-DatabaseUserSql 'mcpmaster' 'mcpmaster_app' 'keep'
        $sql | Should Not Match 'getenv'
        $sql | Should Not Match 'PASSWORD'
    }
    It 'passa a posse do banco e das tabelas ao usuário e tira o CONNECT do PUBLIC só neste banco' {
        $sql = Get-DatabaseUserSql 'mcpmaster' 'mcpmaster_app' 'keep'
        $sql | Should Match ([regex]::Escape('GRANT "mcpmaster_app" TO CURRENT_USER WITH INHERIT TRUE, SET TRUE;'))
        $sql | Should Match ([regex]::Escape('ALTER DATABASE "mcpmaster" OWNER TO "mcpmaster_app";'))
        $sql | Should Match ([regex]::Escape('REVOKE ALL ON DATABASE "mcpmaster" FROM PUBLIC;'))
        $sql | Should Match ([regex]::Escape('GRANT USAGE, CREATE ON SCHEMA public TO "mcpmaster_app";'))
        $sql | Should Match ([regex]::Escape("'mcpmaster_app'::regrole"))
        $sql | Should Not Match 'cutout'
    }
    It 'recusa identificador inválido' {
        { Get-DatabaseUserSql 'mcpmaster; drop' 'mcpmaster_app' 'keep' } | Should Throw
        { Get-DatabaseUserSql 'mcpmaster' 'x"' 'keep' } | Should Throw
    }
}
