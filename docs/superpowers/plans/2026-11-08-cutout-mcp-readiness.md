# Cutout: preparação para o MCP Master — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deixar a API do Cutout pronta para ser consumida pelo MCP Master: API key para máquina-a-máquina, IDs no `POST /api/shorts`, `GET /api/shorts/{id}` e spec OpenAPI com boas descrições.

**Architecture:** Mudanças pequenas e localizadas na `CutOut.Api` (rotas Minimal API + um middleware de autenticação). O Easy Auth do Container Apps passa de "redireciona tudo" para "deixa passar anônimo"; quem decide é o middleware, que aceita sessão Easy Auth do dono **ou** API key.

**Tech Stack:** .NET 10 Minimal APIs, xUnit + Shouldly + `WebApplicationFactory` + Testcontainers (padrão existente), Bicep.

**Spec:** `S:\workspace\pessoal\mcp-master\docs\superpowers\specs\2026-11-08-mcp-master-design.md` (§7)

**Repositório:** `S:\workspace\pessoal\cutout` (git). Trabalhar em branch `feat/mcp-readiness`. Todos os caminhos abaixo são relativos a esse repositório. Comandos de teste rodam em `backend/`.

## Global Constraints

- Seguir `CLAUDE.md`, `backend/CLAUDE.md` e `backend/docs/BOAS-PRATICAS.md` do Cutout (comentários em pt-BR, versões centralizadas em `backend/Directory.Packages.props`).
- JSON em camelCase, enums como string (já configurado em `Program.cs`).
- O painel do Cutout continua protegido pelo login Entra do dono (`ownerObjectId`).
- A API key nunca é logada nem devolvida em resposta.
- `/api/health` continua público.

## Review Focus

- **Header Easy Auth forjado:** requisição anônima com `X-MS-CLIENT-PRINCIPAL-ID: <ownerObjectId>` vinda de fora deve ser barrada. Em produção quem garante é o sidecar do Easy Auth, que sobrescreve/remove esse header; confirmar em produção (Task 3, Step 9).
- **API key vazia/ausente na configuração:** com `Auth:Enabled=true` e `Auth:ApiKey` vazio, nenhuma requisição com header `X-Api-Key` vazio pode passar (Task 3 testa).
- **Navegação do dono no SPA sem sessão:** `GET /` anônimo deve redirecionar para o login, não devolver 401 cru (Task 3 testa).
- **`POST /api/shorts` com fila fora do ar:** continua 503, mas agora com os IDs (marcados Failed) no corpo, para quem chamou poder consultar (Task 1 testa).
- **`GET /api/shorts/{id}` de corte apagado:** 404 com `{ error }` (Task 2 testa).

---

### Task 1: `POST /api/shorts` devolve os IDs criados

**Files:**
- Modify: `backend/src/CutOut.Api/Routes/ShortsRoutes.cs` (handler `MapPost`)
- Test: `backend/tests/CutOut.Api.IntegrationTests/ShortsTests.cs`

**Interfaces:**
- Consumes: `ShortsService.GenerateAsync(...)` → `GenerateShortsResult(Outcome, ShortIds, Error)` (já existe; `ShortIds` já vem preenchido).
- Produces: resposta `202 Accepted` com corpo `{ "shortIds": [int] }`; `503` com `{ "error": string, "shortIds": [int] }`.

- [ ] **Step 1: Write the failing tests** em `ShortsTests.cs`, usando o helper existente `CreateEpisodeWithTemplateAsync`:
  - `Post_ReturnsAcceptedWithCreatedShortIds`: dois highlights válidos → status 202; corpo `shortIds` com 2 ids; os ids existem em `db.Shorts` com `Status == Pending`.
  - `Post_WhenQueueFails_Returns503WithShortIds`: `bus.FailWith = new Exception("x")` → 503; corpo tem `error` e `shortIds` com 1 id.
- [ ] **Step 2: Run** `dotnet test tests/CutOut.Api.IntegrationTests --filter "FullyQualifiedName~ShortsTests.Post_"` — Expected: FAIL (corpo vazio).
- [ ] **Step 3: Implement** no `MapPost`: `_ => Results.Accepted(value: new { shortIds = result.ShortIds })` e o caso `QueueUnavailable` passa a incluir `shortIds = result.ShortIds`. Adicionar `.Produces(202)` tipado com um `record GenerateShortsResponse(IReadOnlyList<int> ShortIds)` para a spec OpenAPI descrever o corpo.
- [ ] **Step 4: Run** o mesmo filtro e depois `dotnet test tests/CutOut.Api.IntegrationTests --filter "FullyQualifiedName~ShortsTests"` — Expected: PASS (inclusive os testes antigos que esperavam 202).
- [ ] **Step 5: Ajustar o frontend** se ele dependia do corpo vazio: `grep -rn "api/shorts" frontend/src`; rodar `cd frontend && npx vitest run` — Expected: PASS.
- [ ] **Step 6: Commit** `feat(api): return created short ids from POST /api/shorts`

### Task 2: `GET /api/shorts/{id}`

**Files:**
- Modify: `backend/src/CutOut.Api/Routes/ShortsRoutes.cs`
- Test: `backend/tests/CutOut.Api.IntegrationTests/ShortsTests.cs`

**Interfaces:**
- Consumes: `ShortsService.GetShortByIdAsync(int id)` (existe; confirmar que inclui `Episode` — se o repositório não fizer `Include`, ajustar `IShortRepository.GetByIdAsync` ou criar `GetByIdWithEpisodeAsync`).
- Produces: `GET /api/shorts/{id:int}` → 200 com o **mesmo formato de item** da listagem (`id, epNum, episodeTitle, headline, startMin, endMin, createdAt, storageKey, status, errorSummary, errorDetail`); 404 `{ error: "Corte não encontrado" }`.

- [ ] **Step 1: Write the failing tests**: `GetById_ReturnsShortWithStatus` (cria com `CreateShortAsync(status: Failed)` e preenche `ErrorSummary`; espera 200, `status == "Failed"`, `epNum == 71`, `headline`) e `GetById_UnknownId_Returns404`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~ShortsTests.GetById_"` — Expected: FAIL (404/405).
- [ ] **Step 3: Implement**: extrair a projeção anônima da listagem para `static object ToDto(Short s)` em `ShortsRoutes` e usá-la nos dois endpoints (sem duplicar o formato).
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~ShortsTests"` — Expected: PASS.
- [ ] **Step 5: Commit** `feat(api): add GET /api/shorts/{id}`

### Task 3: Autenticação por API key ou sessão Easy Auth

**Files:**
- Create: `backend/src/CutOut.Api/Auth/AccessGuardMiddleware.cs`
- Create: `backend/src/CutOut.Api/Auth/AuthOptions.cs`
- Modify: `backend/src/CutOut.Api/Program.cs` (registrar options + `app.UseMiddleware<AccessGuardMiddleware>()` logo após `UseCors`, antes de `UseDefaultFiles`)
- Modify: `backend/src/CutOut.Api/appsettings.json` (seção `Auth` com `Enabled: false`)
- Modify: `infra/apps.bicep` (authConfig + secret + env), `infra/main.bicep` e scripts de deploy que repassam parâmetros (`infra/deploy.ps1`, `infra/cd/deploy.py`, conforme o caminho de `authClientSecret`)
- Test: `backend/tests/CutOut.Api.IntegrationTests/AccessGuardTests.cs` (fábrica própria com `Auth:Enabled=true`)
- Test: `infra/tests/` (ajustar os testes existentes de deploy, se validarem parâmetros)

**Interfaces:**
- Produces:
  - `public sealed class AuthOptions { bool Enabled; string ApiKey; string OwnerObjectId; }` ligado à seção `Auth`.
  - Header da API key: **`X-Api-Key`**.
  - Regras do middleware, nesta ordem, quando `Enabled`:
    1. Caminho `/api/health` → passa.
    2. Header `X-Api-Key` não vazio e igual a `ApiKey` (comparação em tempo constante, `CryptographicOperations.FixedTimeEquals` sobre UTF-8) e `ApiKey` não vazio → passa.
    3. Header `X-MS-CLIENT-PRINCIPAL-ID` igual (ordinal, ignore case) a `OwnerObjectId` → passa.
    4. Caminho começa com `/api/` ou `/openapi/` ou `/scalar/` → `401` com `{ error: "Não autenticado" }`.
    5. Demais (SPA) → `302` para `/.auth/login/aad?post_login_redirect_uri=<path+query codificado>`.
  - Quando `Enabled == false` (local/testes) → passa sempre.

- [ ] **Step 1: Write the failing tests** em `AccessGuardTests.cs` (uma `WebApplicationFactory` derivada de `AppFactory` com `UseSetting("Auth:Enabled","true")`, `Auth:ApiKey = "test-key-123"`, `Auth:OwnerObjectId = "00000000-0000-0000-0000-0000000000aa"`):
  - `Health_IsPublic` → `GET /api/health` 200.
  - `Api_WithoutCredentials_Returns401` → `GET /api/shorts` 401.
  - `Api_WithValidApiKey_Passes` → 200.
  - `Api_WithWrongApiKey_Returns401`.
  - `Api_WithEmptyApiKeyHeader_WhenConfiguredKeyIsEmpty_Returns401` (outra fábrica com `Auth:ApiKey=""`).
  - `Api_WithOwnerPrincipalHeader_Passes` / `Api_WithOtherPrincipalHeader_Returns401`.
  - `OpenApi_WithValidApiKey_Passes` → `GET /openapi/v1.json` 200; sem key → 401.
  - `Spa_WithoutSession_RedirectsToLogin` → `GET /episodes` (client sem auto-redirect) 302 e `Location` começa com `/.auth/login/aad?post_login_redirect_uri=%2Fepisodes`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AccessGuardTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** `AuthOptions` e `AccessGuardMiddleware` conforme as regras acima.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~AccessGuardTests"` e depois a suíte inteira `dotnet test` — Expected: PASS (as fábricas existentes ficam com `Enabled=false`).
- [ ] **Step 5: Infra** em `infra/apps.bicep`:
  - `globalValidation.unauthenticatedClientAction: 'AllowAnonymous'` (remover `redirectToProvider` e `excludedPaths`; manter o provider AAD e `allowedPrincipals`).
  - Novo `@secure() param apiKey string`; secret `cutout-api-key`; envs `Auth__Enabled=true`, `Auth__ApiKey` (secretRef `cutout-api-key`), `Auth__OwnerObjectId=ownerObjectId` no container `api`.
  - Propagar `apiKey` por `main.bicep` e pelos scripts de deploy, seguindo exatamente o caminho que `authClientSecret` já percorre (inclusive o GitHub secret usado no `cd.yml`, nome `CUTOUT_API_KEY`).
- [ ] **Step 6: Run** `az bicep build --file infra/main.bicep` — Expected: sem erros. Rodar os testes de `infra/tests` existentes (`pytest infra/tests` e `Invoke-Pester infra/tests`) — Expected: PASS.
- [ ] **Step 7: Commit** `feat(auth): accept API key or Easy Auth owner session`
- [ ] **Step 8: Deploy** pelo fluxo normal do projeto (após o Tiago criar o secret `CUTOUT_API_KEY` no GitHub com um valor aleatório de 32+ bytes, ex.: `openssl rand -base64 32`). **Pedir confirmação ao Tiago antes de implantar.**
- [ ] **Step 9: Verificar em produção**:
  - `curl -i https://<cutout>/api/shorts` → 401.
  - `curl -i -H "X-Api-Key: <key>" https://<cutout>/api/shorts` → 200.
  - `curl -i -H "X-MS-CLIENT-PRINCIPAL-ID: <ownerObjectId>" https://<cutout>/api/shorts` → **401** (prova que o header forjado não passa).
  - Abrir o painel no navegador → login Entra → funciona como antes.

### Task 4: Spec OpenAPI pronta para LLM

**Files:**
- Modify: `backend/src/CutOut.Api/Routes/ShortsRoutes.cs`, `EpisodesRoutes.cs`, `TemplatesRoutes.cs`
- Test: `backend/tests/CutOut.Api.IntegrationTests/OpenApiTests.cs`

**Interfaces:**
- Produces: estes `operationId` (via `.WithName(...)`), com `.WithSummary(...)` e `.WithDescription(...)` em pt-BR escritos para a LLM (o que faz, quando usar, unidades — ex.: `startMin`/`endMin` em minutos decimais do vídeo do episódio):

| Rota | operationId |
|---|---|
| `POST /api/shorts` | `generateShorts` |
| `GET /api/shorts` | `listShorts` (descrever o filtro `epNum` para "cortes de um episódio") |
| `GET /api/shorts/{id}` | `getShort` |
| `GET /api/episodes` | `listEpisodes` |
| `GET /api/episodes/{id}` | `getEpisode` |
| `GET /api/templates` | `listTemplates` |

  Os parâmetros de query (`epNum`, `from`, `to`, `limit`, `offset`) e os campos de `GenerateShortsRequest`/`HighlightItem` ganham `[Description]` (ou `.WithOpenApi`-equivalente do .NET 10) para aparecerem no schema. `mode` documenta os valores aceitos `equal_split | proportional | fill_equal`.

- [ ] **Step 1: Write the failing test** `OpenApiTests.Spec_HasOperationIdsAndSummaries`: `GET /openapi/v1.json`, percorre `paths` e afirma que cada operationId da tabela existe com `summary` não vazio; afirma que `listShorts` tem parâmetro `epNum` com `description` não vazia.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~OpenApiTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** as anotações.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~OpenApiTests"` — Expected: PASS. Conferir visualmente em `/scalar/v1` localmente.
- [ ] **Step 5: Commit** `docs(api): describe MCP-exposed operations in OpenAPI`
