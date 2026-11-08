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
