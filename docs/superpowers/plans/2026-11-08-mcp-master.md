# MCP Master — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gateway MCP pessoal que importa specs OpenAPI, publica operações escolhidas como ferramentas MCP em servidores `/mcp/{slug}` protegidos por token, executa as chamadas REST e registra cada chamada em banco, com painel React servido pela API.

**Architecture:** Um único projeto ASP.NET Core (.NET 10, Minimal APIs) organizado por feature (`Apis/`, `Servers/`, `Mcp/`, `Logs/`, `Auth/`, `Data/`). O endpoint MCP usa o SDK oficial `ModelContextProtocol.AspNetCore` em modo stateless com `ListToolsHandler`/`CallToolHandler` customizados que leem a configuração do banco a cada requisição, identificando o servidor pelo valor de rota `slug`. O painel (React + Vite) é gerado no `wwwroot`. Deploy num Container App próprio, com Easy Auth em `AllowAnonymous` e um middleware que decide quem passa.

**Tech Stack:** .NET 10, EF Core 10 + Npgsql + EFCore.NamingConventions (snake_case), `ModelContextProtocol.AspNetCore` **2.4.0** (e `ModelContextProtocol` 2.4.0 no projeto de testes, para o cliente), ASP.NET Data Protection + `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`, xUnit + Shouldly + NSubstitute + `Microsoft.AspNetCore.Mvc.Testing` + Testcontainers.PostgreSql; React 18 + Vite + TanStack Query + react-router + Tailwind 3 + Vitest; Bicep; GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-11-08-mcp-master-design.md`

**Referência de padrões:** o repositório `S:\workspace\pessoal\cutout` (estrutura, `Directory.Packages.props`, `AppFactory` + `SharedPostgresContainer` dos testes de integração, Dockerfile multi-stage com frontend, `infra/*.bicep`, `.github/workflows/*`). Quando um passo disser "como no Cutout", copiar o padrão de lá adaptando nomes.

**Pré-requisito:** o plano `2026-11-08-cutout-mcp-readiness.md` não bloqueia este; só a Task 12 (verificação ponta a ponta) depende do Cutout já ter API key.

## Global Constraints

- Versões exatas em `Directory.Packages.props` (gerenciamento central), sem curingas. `ModelContextProtocol.AspNetCore` = `2.4.0`. Demais pacotes nas mesmas versões usadas pelo Cutout (`backend/Directory.Packages.props` de lá).
- Comentários, mensagens de erro para o usuário e mensagens de `isError` para a LLM em **pt-BR**. Identificadores em inglês.
- JSON da API de gestão em camelCase, enums como string.
- A credencial de uma API **nunca** aparece em log, em resposta da API de gestão (só `hasCredential: bool`) nem no `ToolCallLog`.
- Token de servidor MCP: exibido uma única vez; guardado só como hash SHA-256 (hex).
- Nome de ferramenta: regex `^[A-Za-z0-9_-]{1,64}$`; único dentro de um servidor.
- Slug: regex `^[a-z0-9][a-z0-9-]{1,47}$`; imutável depois de criado.
- Erros da API de destino, timeout e rede viram `CallToolResult { IsError = true }` com texto; nunca exceção de protocolo.
- Retenção de `ToolCallLog`: 30 dias.
- Limites (configuráveis em `Mcp:*`): `MaxResponseChars = 50000` (resposta repassada à LLM), `LogExcerptChars = 8000` (resposta/erro gravados no log), timeout padrão por API `30` s.
- Repositório: `S:\workspace\pessoal\mcp-master` (ainda não é git; a Task 1 faz `git init`, branch `main`, remote `origin` = `https://github.com/tiago-aguiar-moreira/mcp-master`, público, já criado com ruleset na `main`: PR obrigatório, sem force push nem exclusão, bypass para admin). Trabalho direto na `main` autorizado pelo Tiago.
- **Push só depois de testes locais verdes** (suíte .NET + Vitest; a partir da Task 12, também o container no Docker). Até a Task 12 existir, o push não implanta nada.

## Review Focus

- **Parâmetro de path com caracteres especiais** (`/`, espaço, `#`): precisa ser escapado com `Uri.EscapeDataString`, não concatenado cru — teste na Task 5.
- **Tipos "errados" vindos da LLM** (número como string, campo extra): repassar como veio; se a API devolver 400, a LLM recebe `isError` com o corpo do 400 para se corrigir — teste na Task 6.
- **Reimportação com `operationId` renomeado**: a antiga vira `RemovedFromSpec` + desativada e some do `tools/list` mesmo se estava vinculada a um servidor; a nova entra desativada — teste na Task 4.
- **Ferramenta desativada/removida chamada mesmo assim** (cliente com `tools/list` em cache): `isError` "Ferramenta não encontrada: {nome}", sem chamada HTTP — teste na Task 7. O caso de **servidor desativado** não chega ao handler: o filtro de token responde HTTP 404 (spec §5.3), não `isError`.
- **Colisão de nomes num servidor** (duas APIs com `listItems`, ou renomear uma operação para o nome de outra já vinculada ao mesmo servidor): rejeitar com 409 e mensagem clara — teste na Task 8.

---

### Task 1: Esqueleto da solução, banco e health

**Files:**
- Create: `.gitignore` (dotnet + node + `.superpowers/`), `README.md` (curto: o que é, como rodar local), `CLAUDE.md` (convenções acima resumidas)
- Create: `backend/McpMaster.slnx`, `backend/Directory.Packages.props`, `backend/Directory.Build.props` (`net10.0`, `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`)
- Create: `backend/src/McpMaster.Api/McpMaster.Api.csproj`, `Program.cs`, `appsettings.json`, `appsettings.Development.json`
- Create: `backend/src/McpMaster.Api/Data/AppDbContext.cs`, `Data/Entities/*.cs`, `Data/DataRegistration.cs`, `Data/Migrations/*` (gerado)
- Create: `backend/tests/McpMaster.UnitTests/*.csproj`, `backend/tests/McpMaster.IntegrationTests/*.csproj`, `IntegrationTests/Fixtures/AppFactory.cs`, `Fixtures/SharedPostgresContainer.cs`
- Create: `docker-compose.yml` (só `postgres:16` na porta 5433 para dev)
- Test: `backend/tests/McpMaster.IntegrationTests/HealthTests.cs`, `DataModelTests.cs`

**Interfaces:**
- Produces (namespace `McpMaster.Api.Data.Entities`):
  - `ApiSource { Guid Id; string Name; string BaseUrl; string? SpecUrl; string? CredentialHeaderName; string? CredentialValueProtected; int TimeoutSeconds = 30; DateTime CreatedAt; DateTime? LastImportedAt; List<ApiOperation> Operations }`
  - `ApiOperation { Guid Id; Guid ApiSourceId; ApiSource ApiSource; string OperationKey; string Method; string PathTemplate; string ImportedName; string? ImportedDescription; string InputSchemaJson; string BindingsJson; string? CustomName; string? CustomDescription; bool Enabled; bool RemovedFromSpec; string? UnsupportedReason; string ToolName => CustomName ?? ImportedName; string? ToolDescription => CustomDescription ?? ImportedDescription }` — índice único `(ApiSourceId, OperationKey)`; `ToolName`/`ToolDescription` não mapeados.
  - `McpServer { Guid Id; string Slug; string Name; string? Instructions; string? TokenHash; bool Enabled = true; DateTime CreatedAt; List<McpServerOperation> Operations }` — índice único em `Slug`.
  - `McpServerOperation { Guid McpServerId; Guid ApiOperationId; ApiOperation ApiOperation }` — PK composta; cascade dos dois lados.
  - `ToolCallLog { long Id; DateTime At; Guid? McpServerId (SetNull); string ServerSlug; string ToolName; string ArgumentsJson; string? HttpMethod; string? Url; int? StatusCode; int DurationMs; bool IsError; string? ResponseExcerpt }` — índice em `At` e em `(McpServerId, At)`.
  - `AppDbContext : DbContext, IDataProtectionKeyContext` com `DbSet`s `ApiSources, ApiOperations, McpServers, McpServerOperations, ToolCallLogs, DataProtectionKeys`; `UseSnakeCaseNamingConvention()`.
  - `services.AddAppDbContext(IConfiguration)` lendo `ConnectionStrings:Database`.
  - Na subida: `await db.Database.MigrateAsync()` (decisão: um só réplica, sem job de migração separado — mais simples que o Cutout).
  - `GET /api/health` → `{ ok: true }`.
  - `public partial class Program {}` para os testes.

- [ ] **Step 1:** `git init`, `.gitignore`, solução e projetos; `dotnet build backend/McpMaster.slnx` — Expected: build OK.
- [ ] **Step 2: Write the failing tests**: `HealthTests.Health_ReturnsOk` (200, `ok == true`); `DataModelTests.CanPersistServerWithLinkedOperation` (cria `ApiSource` + `ApiOperation` + `McpServer` + vínculo, relê com `Include` e confere `ToolName == ImportedName` quando `CustomName` é null); `DataModelTests.DeletingServer_KeepsLogsWithNullServerId`.
- [ ] **Step 3: Run** `dotnet test backend/tests/McpMaster.IntegrationTests` — Expected: FAIL.
- [ ] **Step 4: Implement** entidades, contexto, registro, health; gerar a migration `Initial` (`dotnet ef migrations add Initial -p backend/src/McpMaster.Api -o Data/Migrations`).
- [ ] **Step 5: Run** os testes — Expected: PASS.
- [ ] **Step 6: Commit** `chore: scaffold solution, data model and health`

### Task 2: Proteção de credenciais

**Files:**
- Create: `backend/src/McpMaster.Api/Apis/CredentialProtector.cs`
- Modify: `Program.cs` (`AddDataProtection().SetApplicationName("mcp-master").PersistKeysToDbContext<AppDbContext>()`)
- Test: `backend/tests/McpMaster.UnitTests/Apis/CredentialProtectorTests.cs`

**Interfaces:**
- Produces: `public interface ICredentialProtector { string Protect(string plaintext); string Unprotect(string protectedValue); }` e `CredentialProtector(IDataProtectionProvider)` usando o purpose `"McpMaster.ApiCredential"`. Registrado como singleton.

- [ ] **Step 1: Write the failing tests** (com `new EphemeralDataProtectionProvider()`): `Protect_ThenUnprotect_RoundTrips`; `Protect_DoesNotContainPlaintext`.
- [ ] **Step 2: Run** `dotnet test backend/tests/McpMaster.UnitTests --filter CredentialProtector` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: protect API credentials with Data Protection`

### Task 3: Parser de OpenAPI → operações

**Files:**
- Create: `backend/src/McpMaster.Api/Apis/OpenApi/OpenApiSpecParser.cs`, `ParsedOperation.cs`, `ParameterBinding.cs`, `ToolNames.cs`
- Test: `backend/tests/McpMaster.UnitTests/Apis/OpenApi/OpenApiSpecParserTests.cs`, `ToolNamesTests.cs`, fixtures em `UnitTests/Apis/OpenApi/Specs/*.json` (incluir uma cópia de `/openapi/v1.json` do Cutout gerada localmente, `cutout-v1.json`)

**Decisão:** parser próprio sobre `System.Text.Json` (só JSON; OpenAPI 3.0 e 3.1). Só precisamos de `paths`, parâmetros, `requestBody` JSON e `$ref` para `#/components/...`; uma biblioteca de modelo OpenAPI completa é mais do que o necessário e sua API muda entre versões maiores.

**Interfaces:**
- Produces:
  - `public enum ParameterLocation { Path, Query, Header, Body }`
  - `public sealed record ParameterBinding(string Name, ParameterLocation In, bool Required);` — para `Body`, `Name` é sempre `"body"`.
  - `public sealed record ParsedOperation(string OperationKey, string Method, string PathTemplate, string SuggestedName, string? Description, string InputSchemaJson, IReadOnlyList<ParameterBinding> Bindings, string? UnsupportedReason);`
  - `public static class OpenApiSpecParser { public static IReadOnlyList<ParsedOperation> Parse(string json); }` — lança `OpenApiParseException(string message)` (pt-BR) para JSON inválido/YAML ("Só specs OpenAPI em JSON são suportadas") ou sem `openapi`/`paths`.
  - `public static class ToolNames { public static readonly Regex Valid; public static string Sanitize(string raw); }`
- Regras (os testes fixam cada uma):
  - Métodos considerados: `get, post, put, patch, delete`. `Method` em maiúsculas.
  - `OperationKey` = `operationId` se houver; senão `"{METHOD} {path}"`.
  - `SuggestedName` = `ToolNames.Sanitize(operationId ?? $"{method}_{path}")`: troca todo caractere fora de `[A-Za-z0-9_-]` por `_`, colapsa `_` repetidos, tira `_` das pontas, corta em 64.
  - `Description` = `summary` e `description` unidos por `"\n\n"` (o que existir), `null` se nenhum.
  - Parâmetros: nível do path + nível da operação (a operação sobrescreve por `(name, in)`); `in: cookie` é ignorado. Path params são sempre `Required`.
  - `requestBody` com `application/json` (ou `*+json`) → propriedade `"body"` com o schema resolvido; `Required` = `requestBody.required`. Se o corpo só tiver outros content types → `UnsupportedReason = "Corpo {contentType} não suportado"`.
  - `InputSchemaJson`: `{"type":"object","properties":{...},"required":[...]}`; cada parâmetro vira propriedade com o seu `schema` resolvido e `description` do parâmetro quando houver.
  - `$ref` locais (`#/components/schemas|parameters|requestBodies/...`) são inlinados recursivamente; ao revisitar um `$ref` já na pilha (ciclo) substituir por `{"type":"object"}`. `$ref` externo → `{}`.
  - Colisão de nome entre parâmetro e `body`, ou mesmo nome em `in` diferentes → `UnsupportedReason = "Parâmetros com nomes repetidos: {nome}"`.

- [ ] **Step 1: Write the failing tests**:
  - `Parse_CutoutSpec_FindsGenerateShorts`: no `cutout-v1.json`, existe `OperationKey == "generateShorts"`, `Method == "POST"`, `PathTemplate == "/api/shorts"`, binding `body` obrigatório, e o `InputSchemaJson` contém `highlights` dentro de `body` (prova o `$ref` inlinado).
  - `Parse_PathAndQueryParams_AreBound`: spec mínima `GET /items/{id}?q=` → bindings `id/Path/true`, `q/Query/false`; `required == ["id"]`.
  - `Parse_OperationLevelParamOverridesPathLevel`.
  - `Parse_NoOperationId_UsesMethodAndPath`: `GET /a/{b}` → key `"GET /a/{b}"`, nome `"get_a_b"`.
  - `Parse_MultipartOnlyBody_IsUnsupported`.
  - `Parse_CyclicRef_DoesNotOverflow`.
  - `Parse_Yaml_Throws` (texto `openapi: 3.0.0`).
  - `ToolNames.Sanitize("listShorts")=="listShorts"`, `Sanitize("get /api/x")=="get_api_x"`, nome de 100 chars → 64.
- [ ] **Step 2: Run** `dotnet test backend/tests/McpMaster.UnitTests --filter OpenApi` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: parse OpenAPI specs into tool operations`

### Task 4: Cadastro de APIs, importação e reimportação

**Files:**
- Create: `backend/src/McpMaster.Api/Apis/ApiImportService.cs`, `Apis/SpecFetcher.cs`, `Apis/ApisRoutes.cs`, `Apis/ApiDtos.cs`
- Modify: `Program.cs` (`app.MapApisRoutes()`; `AddHttpClient("spec")`)
- Test: `backend/tests/McpMaster.IntegrationTests/ApisTests.cs`, `ApiImportTests.cs`

**Interfaces:**
- Consumes: `OpenApiSpecParser.Parse`, `ICredentialProtector`.
- Produces:
  - `SpecFetcher.FetchAsync(ApiSource api, CancellationToken ct) -> Task<string>`: GET em `SpecUrl` com o header de credencial (se houver) e o timeout da API; status ≠ 2xx → `SpecFetchException("Falha ao baixar a spec: HTTP {status}")`.
  - `ApiImportService.ImportAsync(Guid apiId, string specJson, CancellationToken ct) -> Task<ImportSummary>`; `record ImportSummary(int Added, int Updated, int Removed, int Unchanged)`.
  - Regras de merge por `OperationKey`:
    - nova → `Enabled = false`, `RemovedFromSpec = false`;
    - existente → atualiza `Method, PathTemplate, ImportedName, ImportedDescription, InputSchemaJson, BindingsJson, UnsupportedReason`; **preserva** `CustomName, CustomDescription, Enabled`; zera `RemovedFromSpec`; se passou a ser `Unsupported`, `Enabled = false`;
    - ausente na spec → `RemovedFromSpec = true`, `Enabled = false` (nunca apaga).
    - Atualiza `LastImportedAt`.
  - Rotas (`/api/apis`):
    - `GET /` → lista `{ id, name, baseUrl, specUrl, hasCredential, credentialHeaderName, timeoutSeconds, lastImportedAt, operationCount, enabledCount }`
    - `POST /` body `{ name, baseUrl, specUrl?, credentialHeaderName?, credentialValue?, timeoutSeconds? }` → 201. Valida `baseUrl` absoluta http/https e `timeoutSeconds` em 1..300.
    - `GET /{id}`, `PUT /{id}` (mesmo body; `credentialValue` ausente = mantém, `""` = remove), `DELETE /{id}` → 204
    - `POST /{id}/import` body opcional `{ specJson }`; sem body usa `SpecFetcher`; → 200 `ImportSummary`; erros de parse/fetch → 422 `{ error }`.
    - `GET /{id}/operations` → `{ id, operationKey, method, pathTemplate, toolName, toolDescription, importedName, importedDescription, customName, customDescription, enabled, removedFromSpec, unsupportedReason }[]`
    - `PATCH /api/operations/{id}` body `{ enabled?, customName?, customDescription? }` (string vazia limpa o custom). `customName` precisa casar `ToolNames.Valid` → senão 400. Não permite `enabled=true` se `RemovedFromSpec` ou `UnsupportedReason != null` → 409. (A checagem de colisão em servidores entra na Task 8.)

- [ ] **Step 1: Write the failing tests**:
  - `ApisTests.Create_StoresCredentialProtected_AndNeverReturnsIt`: POST com `credentialValue="secret"`; resposta e `GET` não contêm `"secret"`, têm `hasCredential == true`; no banco `CredentialValueProtected != "secret"`.
  - `ApiImportTests.Import_NewOperations_StartDisabled` (usa `cutout-v1.json` copiado para o projeto de testes como recurso).
  - `ApiImportTests.Reimport_PreservesCustomizationAndEnabled`.
  - `ApiImportTests.Reimport_RenamedOperationId_MarksOldRemovedAndDisabled_NewDisabled` (Review Focus).
  - `ApiImportTests.Import_InvalidJson_Returns422`.
  - `ApisTests.PatchOperation_InvalidToolName_Returns400`; `PatchOperation_EnableRemoved_Returns409`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~Apis"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: register APIs and import/reimport OpenAPI operations`

### Task 5: Montagem da requisição HTTP a partir dos argumentos

**Files:**
- Create: `backend/src/McpMaster.Api/Mcp/ToolRequestBuilder.cs`
- Test: `backend/tests/McpMaster.UnitTests/Mcp/ToolRequestBuilderTests.cs`

**Interfaces:**
- Consumes: `ParameterBinding` (desserializado de `ApiOperation.BindingsJson`).
- Produces: `public static class ToolRequestBuilder { public static ToolRequestBuildResult Build(string baseUrl, string method, string pathTemplate, IReadOnlyList<ParameterBinding> bindings, IReadOnlyDictionary<string, JsonElement>? arguments); }` com `record ToolRequestBuildResult(HttpRequestMessage? Request, string? Error)`.
  - Argumento obrigatório ausente → `Error = "Parâmetro obrigatório ausente: {nome}"`, `Request = null`.
  - Path: valor convertido para string (`JsonElement` string → `GetString()`, demais → `GetRawText()`) e escapado com `Uri.EscapeDataString`.
  - Query: mesma conversão; arrays viram parâmetros repetidos (`?tag=a&tag=b`); ausentes opcionais são omitidos.
  - Header: mesma conversão.
  - Body: `JsonContent`/`StringContent` com o `GetRawText()` do argumento `body`, `application/json`.
  - URL final = `baseUrl` sem `/` final + path; argumentos não declarados são ignorados.
  - Não injeta credencial (isso é do executor).

- [ ] **Step 1: Write the failing tests**: `Build_SubstitutesAndEscapesPathParams` (`id = "a/b c"` → `/items/a%2Fb%20c`, Review Focus); `Build_QueryArrayRepeats`; `Build_NumberArgument_IsRawText` (`epNum: 71` → `?epNum=71`); `Build_MissingRequired_ReturnsError`; `Build_Body_IsSentAsJson`; `Build_TrailingSlashBaseUrl_NoDoubleSlash`.
- [ ] **Step 2: Run** `--filter ToolRequestBuilder` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: build downstream HTTP requests from tool arguments`

### Task 6: Execução da ferramenta e log da chamada

**Files:**
- Create: `backend/src/McpMaster.Api/Mcp/ToolExecutor.cs`, `Mcp/McpOptions.cs`, `Logs/ToolCallLogWriter.cs`
- Modify: `Program.cs` (`Configure<McpOptions>(section "Mcp")`, `AddHttpClient("downstream")`)
- Test: `backend/tests/McpMaster.UnitTests/Mcp/ToolExecutorTests.cs` (com `HttpMessageHandler` falso e `ToolCallLogWriter` substituído)

**Interfaces:**
- Consumes: `ToolRequestBuilder.Build`, `ICredentialProtector.Unprotect`.
- Produces:
  - `McpOptions { int MaxResponseChars = 50000; int LogExcerptChars = 8000; }`
  - `public interface IToolCallLogWriter { Task WriteAsync(ToolCallLog entry, CancellationToken ct); }` — implementação grava no banco num escopo próprio; exceção é capturada e logada via `ILogger` (nunca propaga).
  - `ToolExecutor.ExecuteAsync(McpServer server, ApiOperation op, IReadOnlyDictionary<string, JsonElement>? args, CancellationToken ct) -> Task<CallToolResult>`:
    - erro do builder → `IsError`, texto = erro, log com `StatusCode = null`.
    - injeta `CredentialHeaderName: Unprotect(CredentialValueProtected)` se configurado.
    - timeout via `CancellationTokenSource.CancelAfter(TimeoutSeconds)` → `IsError`, `"Tempo limite de {n}s excedido ao chamar {METHOD} {path}"`.
    - `HttpRequestException` → `IsError`, `"Falha de rede ao chamar {METHOD} {path}: {mensagem}"`.
    - status ≥ 400 → `IsError`, `"HTTP {status} {reason}\n{corpo}"`.
    - sucesso: content type `application/json`, `*+json` ou `text/*` → texto; outro → `"A operação devolveu conteúdo binário ({contentType}, {tamanho} bytes), que não é repassado."` (sem ler o corpo inteiro: usar `Content-Length`, ou `desconhecido`).
    - texto acima de `MaxResponseChars` → corta e acrescenta `"\n\n[resposta truncada: {MaxResponseChars} de {total} caracteres]"`.
    - sempre grava um `ToolCallLog` (`Url` sem credencial; `ResponseExcerpt` cortado em `LogExcerptChars`; `DurationMs` via `Stopwatch`).

- [ ] **Step 1: Write the failing tests**: `Execute_Success_ReturnsJsonText_AndLogs`; `Execute_InjectsCredentialHeader_AndLogDoesNotContainIt`; `Execute_400_ReturnsIsErrorWithBody` (Review Focus: LLM corrige); `Execute_Timeout_ReturnsIsError`; `Execute_Binary_ReturnsDescription`; `Execute_LargeResponse_IsTruncatedWithNotice`; `Execute_MissingRequiredArg_DoesNotCallHttp`; `Execute_LogWriterThrows_StillReturnsResult`.
- [ ] **Step 2: Run** `--filter ToolExecutor` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: execute tool calls against downstream APIs and log them`

### Task 7: Endpoint MCP `/mcp/{slug}` com token

**Files:**
- Create: `backend/src/McpMaster.Api/Mcp/McpEndpoint.cs` (registro + handlers), `Mcp/McpTokenFilter.cs`, `Mcp/ServerToolResolver.cs`, `Servers/TokenHasher.cs`
- Modify: `Program.cs`
- Test: `backend/tests/McpMaster.IntegrationTests/McpEndpointTests.cs` (cliente do SDK `ModelContextProtocol` 2.4.0 contra o `TestServer`; `HttpClient` "downstream" com handler falso que registra as requisições)

**Interfaces:**
- Produces:
  - `TokenHasher.NewToken() -> string` = `"mcpm_" + Base64Url(32 bytes aleatórios)`; `TokenHasher.Hash(string token) -> string` (SHA-256 hex minúsculo); `TokenHasher.Matches(string token, string hash) -> bool` (`FixedTimeEquals`).
  - `ServerToolResolver.GetToolsAsync(string slug, CancellationToken) -> Task<(McpServer? Server, IReadOnlyList<ApiOperation> Tools)>`: só servidor `Enabled`; só operações `Enabled && !RemovedFromSpec && UnsupportedReason == null`, com `ApiSource` carregado.
  - Registro:
    ```csharp
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "mcp-master", Version = "1.0.0" })
        .WithHttpTransport(o => {
            o.Stateless = true;
            o.ConfigureSessionOptions = McpEndpoint.ConfigureSessionAsync; // define ServerInstructions = server.Instructions
        })
        .WithListToolsHandler(McpEndpoint.ListToolsAsync)
        .WithCallToolHandler(McpEndpoint.CallToolAsync);
    app.MapMcp("/mcp/{slug}").AddEndpointFilter<McpTokenFilter>();
    ```
    Os handlers obtêm o slug via `IHttpContextAccessor` (`HttpContext.GetRouteValue("slug")`) a partir de `context.Services`. Conferir os nomes exatos de `WithHttpTransport`/handlers na versão 2.4.0 (docs do SDK: `docs/concepts/stateless/stateless.md` e o sample `AspNetCoreMcpPerSessionTools`).
  - `ListToolsAsync` → `Tool { Name = op.ToolName, Description = op.ToolDescription, InputSchema = JsonElement.Parse(op.InputSchemaJson) }`.
  - `CallToolAsync` → resolve por `ToolName`; não encontrada → `IsError`, `"Ferramenta não encontrada: {nome}"`; senão `ToolExecutor.ExecuteAsync`.
  - `McpTokenFilter`: servidor inexistente ou desativado → 404 sem corpo; sem `Authorization: Bearer` ou hash não confere → 401 sem corpo.

- [ ] **Step 1: Write the failing tests**:
  - `ListTools_ReturnsOnlyEnabledLinkedOperations` (uma ativa, uma desativada, uma `RemovedFromSpec` vinculadas → só a ativa).
  - `CallTool_ForwardsToDownstream_AndReturnsText` (handler falso devolve `{"ok":true}`; confere método/URL/header de credencial recebidos; confere `ToolCallLog` gravado).
  - `CallTool_DisabledTool_ReturnsIsErrorWithoutHttp` (Review Focus).
  - `Request_WithoutToken_Returns401`; `Request_WrongToken_Returns401`; `Request_UnknownSlug_Returns404`; `Request_DisabledServer_Returns404`.
  - `TokenHasher` unit tests em `UnitTests/Servers/TokenHasherTests.cs`: prefixo `mcpm_`, `Matches` true/false.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~McpEndpoint|FullyQualifiedName~TokenHasher"` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: expose configured tools via MCP endpoint per server`

### Task 8: Gestão de servidores MCP

**Files:**
- Create: `backend/src/McpMaster.Api/Servers/ServersRoutes.cs`, `Servers/ServerDtos.cs`
- Modify: `backend/src/McpMaster.Api/Apis/ApisRoutes.cs` (checagem de colisão no `PATCH /api/operations/{id}`)
- Test: `backend/tests/McpMaster.IntegrationTests/ServersTests.cs`

**Interfaces:**
- Consumes: `TokenHasher`.
- Produces (`/api/servers`):
  - `GET /` → `{ id, slug, name, enabled, hasToken, toolCount }[]`
  - `POST /` `{ slug, name, instructions? }` → 201; slug inválido → 400; duplicado → 409.
  - `GET /{id}` → `{ id, slug, name, instructions, enabled, hasToken, operationIds: Guid[] }`
  - `PUT /{id}` `{ name, instructions?, enabled }` (slug não é editável).
  - `DELETE /{id}` → 204.
  - `PUT /{id}/operations` `{ operationIds: Guid[] }` → substitui os vínculos; se dois `ToolName` repetirem → 409 `{ error: "Nomes de ferramenta repetidos neste servidor: {nomes}" }`.
  - `POST /{id}/token` → 200 `{ token }` (gera e substitui; o antigo deixa de valer).
  - Colisão no rename: `PATCH /api/operations/{id}` com `customName` que colide com outra operação vinculada a qualquer servidor em que esta também esteja → 409.

- [ ] **Step 1: Write the failing tests**: `Create_InvalidSlug_Returns400`; `Create_DuplicateSlug_Returns409`; `Update_CannotChangeSlug` (body com slug é ignorado; slug continua o original); `LinkOperations_DuplicateToolNames_Returns409` (Review Focus); `RenameOperation_CollidingInSharedServer_Returns409` (Review Focus); `GenerateToken_ReturnsTokenOnce_AndOldStopsWorking` (usa o endpoint MCP da Task 7 para provar).
- [ ] **Step 2: Run** `--filter ServersTests` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: manage MCP servers, tool links and tokens`

### Task 9: Consulta e retenção de logs

**Files:**
- Create: `backend/src/McpMaster.Api/Logs/LogsRoutes.cs`, `Logs/LogRetentionService.cs`
- Test: `backend/tests/McpMaster.IntegrationTests/LogsTests.cs`

**Interfaces:**
- Produces:
  - `GET /api/logs?serverId=&tool=&errorsOnly=&page=1&pageSize=50` (pageSize 1..200) → `{ total, items: [{ id, at, serverSlug, toolName, statusCode, durationMs, isError }] }` ordenado por `at` desc.
  - `GET /api/logs/{id}` → todos os campos.
  - `LogRetentionService : BackgroundService` — a cada 6 h chama `PurgeAsync(DateTime utcNow, CancellationToken)`, que apaga (`ExecuteDeleteAsync`) logs com `At < utcNow.AddDays(-30)` e devolve a quantidade.

- [ ] **Step 1: Write the failing tests**: `List_FiltersByServerToolAndErrors`; `List_IsPaginatedNewestFirst`; `Get_ReturnsDetail`; `Purge_DeletesOnlyOlderThan30Days` (resolve o serviço e chama `PurgeAsync` com data fixa).
- [ ] **Step 2: Run** `--filter LogsTests` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `feat: query and purge tool call logs`

### Task 10: Autenticação do painel/API de gestão

**Files:**
- Create: `backend/src/McpMaster.Api/Auth/AuthOptions.cs`, `Auth/AccessGuardMiddleware.cs`
- Modify: `Program.cs` (middleware antes de `UseDefaultFiles`/rotas), `appsettings.json` (`Auth: { Enabled: false }`)
- Test: `backend/tests/McpMaster.IntegrationTests/AccessGuardTests.cs`

**Interfaces:**
- Produces: `AuthOptions { bool Enabled; string OwnerObjectId; }`. Com `Enabled`:
  1. `/api/health` e qualquer caminho que comece com `/mcp/` → passa (o `/mcp` tem o próprio filtro de token).
  2. `X-MS-CLIENT-PRINCIPAL-ID` igual a `OwnerObjectId` (ordinal ignore case, `OwnerObjectId` não vazio) → passa.
  3. `/api/*` → 401 `{ error: "Não autenticado" }`.
  4. Demais → 302 para `/.auth/login/aad?post_login_redirect_uri=<path+query codificado>`.
  Mesmo desenho do `AccessGuardMiddleware` do Cutout, sem API key.

- [ ] **Step 1: Write the failing tests** (fábrica com `Auth:Enabled=true`, `Auth:OwnerObjectId` fixo): `Health_IsPublic`; `Mcp_BypassesGuard_ButNeedsToken` (sem principal e com token válido → 200 no `initialize`); `Api_WithoutPrincipal_Returns401`; `Api_WithOwnerPrincipal_Passes`; `Api_WithOtherPrincipal_Returns401`; `Spa_WithoutSession_RedirectsToLogin`.
- [ ] **Step 2: Run** `--filter AccessGuardTests` — Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** a suíte inteira `dotnet test backend/McpMaster.slnx` — Expected: PASS.
- [ ] **Step 5: Commit** `feat: guard admin API with Easy Auth owner principal`

### Task 11: Painel web

**Files:**
- Create: `frontend/` (Vite + React 18 + react-router + TanStack Query + Tailwind 3 + Vitest, mesmas versões do `frontend/package.json` do Cutout); `vite.config.js` com proxy `/api` e `/mcp` → `http://localhost:5080` em dev
- Create: `frontend/src/api.js` (fetch wrapper; em 401 recarrega a página para o Easy Auth redirecionar)
- Create: páginas `src/pages/Apis.jsx`, `ApiDetail.jsx`, `Servers.jsx`, `ServerDetail.jsx`, `Logs.jsx`; `src/lib/connectionSnippets.js`
- Test: `frontend/src/lib/connectionSnippets.test.js`

**Interfaces:**
- Consumes: as rotas das Tasks 4, 8 e 9.
- Produces: `buildConnectionSnippets(origin, slug, token) -> { claudeCode: string, claudeDesktop: string }`:
  - `claudeCode` = `claude mcp add --transport http {slug} {origin}/mcp/{slug} --header "Authorization: Bearer {token}"`
  - `claudeDesktop` = JSON (2 espaços de indentação) da entrada `"{slug}": { "command": "npx", "args": ["-y", "mcp-remote", "{origin}/mcp/{slug}", "--header", "Authorization:Bearer ${MCP_TOKEN}"], "env": { "MCP_TOKEN": "{token}" } }`
- **Estilo visual:** seguir `docs/design/DESIGN.md` (Estilo Fluent AI, fonte: https://designmd.app.br/library/estilo-fluent-ai). Aplicar ao painel os tokens e componentes: azul `#0078D4` como destaque/foco/links, texto `#2F2F2F` (nunca `#000`), neutros `#F2F2F2`/`#FFFFFF`, sucesso `#107C10`; Segoe UI (fallback `system-ui`) e JetBrains Mono para código, métodos, caminhos, tokens e JSON; raios 4/8/12 px (base 4); cards com borda 1px + `0 2px 12px rgba(0,0,0,0.06)`; botão primário peso 600, hover escurece 8%, active `translateY(-1px)`; botão secundário com borda 1.5px; inputs com label acima e anel de foco 2px com offset 2px; item ativo da navegação com indicador azul e peso 500; skeleton com shimmer no lugar de spinner; estados vazios com ícone + texto + ação; ícones Lucide (`lucide-react`), sem emojis; animar só `transform`/`opacity` (200–300 ms, ease-out); tema claro e escuro com alternância. Itens de landing page do DESIGN.md (hero, zig-zag, gradientes de seção) não se aplicam ao painel. Tokens em `tailwind.config.js` (`theme.extend.colors/borderRadius/boxShadow/fontFamily`) e `darkMode: 'class'`.
- Telas (layout aprovado no mockup `docs/design/painel-mockup.html`):
  - **APIs:** lista + formulário de cadastro/edição (credencial como campo senha, write-only, com "remover credencial"); botão **Importar spec** (por URL ou colando o JSON) mostrando o `ImportSummary`.
  - **Detalhe da API:** tabela de operações com método, caminho, nome da ferramenta, toggle ativo, edição inline de nome/descrição (mostrando o valor importado como referência e "restaurar"); operações `removedFromSpec`/`unsupportedReason` aparecem marcadas e com toggle bloqueado.
  - **Servidores:** lista + criar (slug, nome, instruções).
  - **Detalhe do servidor:** editar nome/instruções/ativo; selecionar operações ativas (agrupadas por API) e salvar (mostra o erro 409 de colisão); **Gerar token** com aviso de que só aparece uma vez, exibindo URL, token e os dois snippets com botão copiar.
  - **Logs:** tabela paginada com filtros (servidor, ferramenta, só erros) e botão atualizar; clique abre o detalhe (argumentos e resposta formatados).
- [ ] **Step 1: Write the failing test** `connectionSnippets.test.js` com os dois formatos exatos acima (origin `https://x.io`, slug `cutout`, token `mcpm_abc`).
- [ ] **Step 2: Run** `cd frontend && npx vitest run` — Expected: FAIL.
- [ ] **Step 3: Implement** `connectionSnippets.js` e as telas.
- [ ] **Step 4: Run** `npx vitest run` e `npm run build` — Expected: PASS / build OK.
- [ ] **Step 5: Verificar no navegador** (skill `run` ou Playwright): subir `docker compose up -d`, `dotnet run --project backend/src/McpMaster.Api` e `npm run dev`; cadastrar o Cutout local (`http://localhost:8080`, spec `/openapi/v1.json`), importar, ativar `listShorts`, criar servidor `cutout`, vincular, gerar token; conectar o Claude Code com o snippet e pedir "liste os cortes do episódio 71"; conferir o log na tela. Expected: a chamada aparece no log com status 200.
- [ ] **Step 6: Commit** `feat: admin panel`

### Task 12: Container, infraestrutura e deploy automatizado (GitHub Actions)

O deploy é do GitHub Actions: cada push na `main` aplica o Bicep inteiro (idempotente) e implanta a imagem daquele commit. Na máquina do Tiago só roda um bootstrap, uma vez, para o que exige permissão de administrador no Entra/assinatura. Diferente do Cutout, não há `deploy.ps1` de rotina: rollback é um `workflow_dispatch` com a tag de uma imagem anterior.

**Files:**
- Create: `backend/src/McpMaster.Api/Dockerfile` (multi-stage como o do Cutout: node build do `frontend` → `wwwroot`; `Urls=http://+:8080`)
- Create: `infra/main.bicep` (escopo resource group `mcpmaster-rg`), param `deployApp bool`:
  - Sempre: Log Analytics, Container Apps Environment (Consumption), ACR Basic com `adminUserEnabled: true` (a app puxa a imagem com `listCredentials()`, como no Cutout — sem role assignment, então o CD não precisa de permissão de RBAC).
  - Com `deployApp`: Container App `mcpmaster-api` (0.25 vCPU / 0.5 Gi, `minReplicas: 0`, `maxReplicas: 1`, ingress externo 8080, revisão Single), `authConfigs/current` com AAD (App Registration próprio) e `unauthenticatedClientAction: 'AllowAnonymous'`, `allowedPrincipals` = dono.
  - Secrets da app: `db-connection`, `microsoft-provider-authentication-secret`, `acr-password`. Env: `ConnectionStrings__Database`, `Auth__Enabled=true`, `Auth__OwnerObjectId`, `ASPNETCORE_ENVIRONMENT=Production`.
  - Params `@secure()`: `dbConnection`, `authClientSecret`. Params: `image`, `authClientId`, `ownerObjectId`. Output: `apiFqdn`.
- Create: `infra/bootstrap.ps1` (uma vez, conta de administrador; idempotente; `-WhatIf` mostra o plano). Cria/garante:
  1. o resource group `mcpmaster-rg`;
  2. o App Registration do Easy Auth (`mcpmaster-easyauth`) e o client secret. O redirect `https://<fqdn>/.auth/login/aad/callback` depende do FQDN, que só existe depois do 1º deploy: o bootstrap aplica o `main.bicep` com `deployApp=false` (cria o ambiente, que fixa o domínio) e calcula o FQDN `mcpmaster-api.<defaultDomain>`;
  3. a identidade do CD: App Registration `mcpmaster-github` + service principal, federated credential para `repo:tiago-aguiar-moreira/mcp-master:environment:production`, role **Contributor só em `mcpmaster-rg`**;
  4. o GitHub (via `gh`): environment `production` restrito à branch `main`; variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `RESOURCE_GROUP=mcpmaster-rg`, `AUTH_CLIENT_ID`, `OWNER_OBJECT_ID`; secrets do environment `DB_CONNECTION` (connection string do banco `mcpmaster` no Postgres compartilhado, com a senha dos segredos locais do Cutout) e `AUTH_CLIENT_SECRET`.
  Nenhum segredo é impresso; nada vai para arquivo versionado.
- Create: `.github/workflows/ci.yml` (em PR e push: build + `dotnet test` + `npx vitest run`; reutilizável via `workflow_call`).
- Create: `.github/workflows/cd.yml` (push na `main` e `workflow_dispatch` com input opcional `image_tag` para rollback), `environment: production`, `concurrency: cd` sem cancelar o run em andamento. Jobs:
  1. `ci` (reusa o `ci.yml`; pulado em rollback);
  2. `deploy`: `azure/login` OIDC → `az deployment group create` com `deployApp=false` (garante ACR/ambiente) → `az acr build`/`docker push` da imagem com tag = SHA completo (pulado em rollback) → `az deployment group create` com `deployApp=true` e `image=<acr>/mcpmaster-api:<tag>` → espera a revisão nova ficar `latestReadyRevisionName` e a única ativa (falha com mensagem clara em até 10 min, deixando a anterior no ar) → `GET https://<fqdn>/api/health` = 200.
- Modify (**repositório do Cutout**): `S:\workspace\pessoal\cutout\infra\shared-database\main.bicep` — acrescentar `'mcpmaster'` em `databaseNames` (commit separado no repo do Cutout; é a única mudança no Cutout que este plano faz).

- [ ] **Step 1:** `docker build -f backend/src/McpMaster.Api/Dockerfile -t mcpmaster-api .` — Expected: build OK; `docker run` com connection string para um Postgres local responde `/api/health` 200, `/api/apis` sem credencial 200 (Development) e, com `ASPNETCORE_ENVIRONMENT=Production` + `Auth__*`, `/api/apis` sem credencial 401.
- [ ] **Step 2:** `az bicep build --file infra/main.bicep` — Expected: sem erros. `actionlint` (ou `gh workflow view` após o push) nos dois workflows — Expected: sem erros.
- [ ] **Step 3: Commit** `chore: container, Azure infra and automated deploy`
- [ ] **Step 4: Bootstrap e banco** — **pedir confirmação ao Tiago antes** (cria recursos pagos, App Registrations e role assignment): banco `mcpmaster` via `cutout\infra\shared-database\deploy.ps1`, depois `infra/bootstrap.ps1 -WhatIf`, mostrar o plano, e `infra/bootstrap.ps1`.
- [ ] **Step 5: Primeiro deploy pelo GitHub Actions** — push na `main` (só depois dos testes locais verdes) → `cd.yml` verde. Expected: o run aplica o Bicep, publica a imagem e termina com `/api/health` 200.
- [ ] **Step 6: Verificar em produção**:
  - `curl -i -X POST https://<fqdn>/mcp/<slug> -H "Authorization: Bearer <token>" -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"curl","version":"1"}}}'` → **200** (o Easy Auth não pode barrar o Bearer `mcpm_…`).
  - Anônimo: `curl -i -H "X-MS-CLIENT-PRINCIPAL-ID: <owner oid>" https://<fqdn>/api/apis` → **401**.
  - `curl -i https://<fqdn>/api/health` → 200.
  - `curl -i https://<fqdn>/api/apis` → 401.
  - `curl -i -H "X-MS-CLIENT-PRINCIPAL-ID: <ownerObjectId>" https://<fqdn>/api/apis` → **401** (header forjado não passa).
  - Navegador → login Entra → painel abre.
  - Cadastrar o Cutout de produção (API key em `X-Api-Key`), importar, ativar `generateShorts`, `getShort`, `listShorts`, `listEpisodes`, `listTemplates`, criar o servidor `cutout`, gerar token, conectar Claude Code **e** Claude Desktop com os snippets, pedir "quais cortes o episódio X tem?" → resposta correta e log gravado.
- [ ] **Step 7: Rollback de verdade** — `gh workflow run cd.yml -f image_tag=<sha anterior>` → Expected: revisão com a imagem anterior ativa e `/api/health` 200; depois `gh workflow run cd.yml` sem input volta para a `main`.
