# MCP Master

Plataforma pessoal (.NET 10) que transforma endpoints REST importados de um OpenAPI em tools MCP, agrupadas em servidores MCP expostos pela própria API.

## Rodar localmente

```bash
docker compose up -d                     # Postgres 16 na porta 5433
dotnet run --project backend/src/McpMaster.Api   # http://localhost:5080
curl http://localhost:5080/api/health    # { "ok": true }
```

As migrations são aplicadas na subida da API.

## Autorização na execução

Operações `DELETE` entram na importação com **Pedir autorização** ligado; dá para ligar ou desligar por operação no painel, e a reimportação preserva a escolha. A tool marcada é publicada com `_meta["anthropic/requiresUserInteraction"]` (Claude Code v2.1.199 ou superior pede confirmação em toda chamada) e `destructiveHint` (usado por clientes como o ChatGPT). Quem exibe a confirmação é o cliente: a API não bloqueia a chamada. Depois de mudar a opção, reconecte o servidor no cliente para recarregar as tools.

## Testes

```bash
dotnet test backend/McpMaster.slnx       # os de integração usam Testcontainers (Docker ligado)
```

## Deploy

Azure Container Apps (`mcpmaster-rg`), com o Postgres compartilhado do Cutout (banco `mcpmaster`). O banco é criado pelo próprio bootstrap (`infra/database.bicep`, só o banco; o servidor é do Cutout e não é alterado), e a API conecta com o usuário próprio `mcpmaster_app`, dono do banco e das tabelas, sem acesso aos bancos das outras aplicações. Quem implanta é o GitHub Actions; na máquina só roda, uma vez, o bootstrap.

**Bootstrap (uma vez).** Pré-requisitos: `az login` com uma conta administradora (cria app registrations e atribui papel na assinatura), `gh auth login` com admin no repositório, os segredos locais do Cutout (`cutout\infra\.deploy.local.json`, com `sharedPostgresPassword`), `psql` 15+ (`-PsqlPath`, se não estiver no PATH) e o IP da máquina liberado no firewall do servidor.

```powershell
.\infra\bootstrap.ps1 -WhatIf   # mostra o plano, não altera nada
.\infra\bootstrap.ps1           # banco e usuário, resource group, núcleo, Easy Auth, identidade OIDC do CD e configuração do GitHub
```

**Domínio próprio.** `https://mcpmaster.tiagoaguiardev.com.br` (padrão do `-CustomDomain` do bootstrap). No DNS: CNAME `mcpmaster` → FQDN da app e TXT `asuid.mcpmaster` → `customDomainVerificationId` (saída do Bicep). O bootstrap grava a variable `CUSTOM_DOMAIN` e põe o domínio no redirect do Easy Auth; o `cd.yml` adiciona o domínio e emite o certificado gerenciado na primeira vez (duas fases) e depois só o reaplica. O endereço `*.azurecontainerapps.io` continua funcionando.

A senha do `mcpmaster_app` é gerada quando o usuário é criado e não muda ao rodar o bootstrap de novo. Para trocá-la: `.\infra\bootstrap.ps1 -RotateDatabasePassword` e, logo depois, `gh workflow run cd.yml` (a API só volta a conectar com a revisão nova).

**Deploy.** Push na `main` faz o deploy (`.github/workflows/cd.yml`): testes, Bicep, imagem `mcpmaster-api:<sha>` no ACR, revisão nova e `/api/health` 200.

**Imagens.** Ficam no Container Registry compartilhado do `registry-shared-rg` (repositório do Cutout, `infra/shared-registry/`), sem usuário admin: a app puxa com a identidade `mcpmaster-registry-pull` (AcrPull) e o CD publica com AcrPush. O bootstrap dá esses acessos e grava a variable `ACR_NAME` chamando o `infra/registry-access.ps1`, que também roda sozinho.

**Rollback.** `gh workflow run cd.yml -f image_tag=<sha>` implanta uma imagem já publicada (SHA completo do commit). `gh workflow run cd.yml` sem input volta para a `main`.
