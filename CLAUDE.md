# MCP Master

Plataforma pessoal que transforma endpoints REST (importados de OpenAPI) em tools MCP.

## Estrutura

- `backend/McpMaster.slnx`: solução. API em `backend/src/McpMaster.Api`, testes em `backend/tests/McpMaster.UnitTests` e `McpMaster.IntegrationTests`.
- `docker-compose.yml`: só o Postgres 16 de desenvolvimento (porta 5433).
- API em desenvolvimento: `http://localhost:5080`.

## Convenções

- Mensagens ao usuário e comentários em pt-BR; identificadores em inglês.
- JSON em camelCase, enums como string.
- Versões exatas, gerenciadas centralmente em `backend/Directory.Packages.props` (sem curingas).
- `TreatWarningsAsErrors` ligado: build e testes devem terminar sem warnings.
- TDD: teste falhando primeiro, depois a implementação.
- Migrations: `dotnet ef migrations add <Nome> -p backend/src/McpMaster.Api -o Data/Migrations` (com `ASPNETCORE_ENVIRONMENT=Development`); aplicadas na subida da API.
- Testes de integração usam Testcontainers (`SharedPostgresContainer` + `AppFactory`).
