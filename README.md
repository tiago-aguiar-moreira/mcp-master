# MCP Master

Plataforma pessoal (.NET 10) que transforma endpoints REST importados de um OpenAPI em tools MCP, agrupadas em servidores MCP expostos pela própria API.

## Rodar localmente

```bash
docker compose up -d                     # Postgres 16 na porta 5433
dotnet run --project backend/src/McpMaster.Api   # http://localhost:5080
curl http://localhost:5080/api/health    # { "ok": true }
```

As migrations são aplicadas na subida da API.

## Testes

```bash
dotnet test backend/McpMaster.slnx       # os de integração usam Testcontainers (Docker ligado)
```

## Deploy

Azure Container Apps (`mcpmaster-rg`), com o Postgres compartilhado do Cutout (banco `mcpmaster`). Quem implanta é o GitHub Actions; na máquina só roda, uma vez, o bootstrap.

**Bootstrap (uma vez).** Pré-requisitos: `az login` com uma conta administradora (cria app registrations e atribui papel na assinatura), `gh auth login` com admin no repositório, os segredos locais do Cutout (`cutout\infra\.deploy.local.json`, com `sharedPostgresPassword`) e o banco `mcpmaster` criado por `cutout\infra\shared-database\deploy.ps1`.

```powershell
.\infra\bootstrap.ps1 -WhatIf   # mostra o plano, não altera nada
.\infra\bootstrap.ps1           # resource group, núcleo, Easy Auth, identidade OIDC do CD e configuração do GitHub
```

**Deploy.** Push na `main` faz o deploy (`.github/workflows/cd.yml`): testes, Bicep, imagem `mcpmaster-api:<sha>` no ACR, revisão nova e `/api/health` 200.

**Rollback.** `gh workflow run cd.yml -f image_tag=<sha>` implanta uma imagem já publicada (SHA completo do commit). `gh workflow run cd.yml` sem input volta para a `main`.
