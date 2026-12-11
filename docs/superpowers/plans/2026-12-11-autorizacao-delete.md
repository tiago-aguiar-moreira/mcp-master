# Autorização em tools DELETE: plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Toda operação `DELETE` importada vira, por padrão, uma tool que pede autorização na execução.

**Architecture:** Um booleano `RequiresApproval` em `ApiOperation`, definido na importação e editável no painel. O `tools/list` traduz o booleano em marcações do protocolo MCP; a execução da tool não muda.

**Tech Stack:** .NET (Minimal API, EF Core, PostgreSQL), ModelContextProtocol 2.4.0, React 18.

**Spec:** `docs/superpowers/specs/2026-12-11-autorizacao-delete-design.md`

## Global Constraints

- Mensagens ao usuário e comentários em pt-BR; identificadores em inglês.
- JSON em camelCase.
- `TreatWarningsAsErrors` ligado: build e testes sem warnings.
- TDD: teste falhando primeiro.
- Nenhum pacote novo.
- Rótulo no painel: exatamente `Pedir autorização`.
- Trabalhar em uma branch `feat/autorizacao-delete`, não na `main`.

## Review Focus

- `DELETE` já importado antes da mudança: deve ficar marcado depois da migration (Task 1).
- Ligar/desligar "Ativa" ou renomear a tool: não pode alterar `requiresApproval` (Task 2).
- `DELETE` desmarcado pelo usuário e reimportado: continua desmarcado (Task 2).
- Operação que muda de `GET` para `DELETE` na spec: passa a pedir autorização (Task 1).
- Tool não marcada: sai sem `_meta` e sem `annotations`, como hoje (Task 3).

---

### Task 1: Dado, migration e importação

**Files:**
- Modify: `backend/src/McpMaster.Api/Data/Entities/ApiOperation.cs`
- Modify: `backend/src/McpMaster.Api/Apis/ApiImportService.cs`
- Modify: `backend/src/McpMaster.Api/Apis/ApiDtos.cs`, `backend/src/McpMaster.Api/Apis/ApisRoutes.cs` (só a resposta)
- Create: `backend/src/McpMaster.Api/Data/Migrations/*_AddRequiresApproval.cs` (gerada)
- Test: `backend/tests/McpMaster.IntegrationTests/ApiImportTests.cs`
- Test: `backend/tests/McpMaster.IntegrationTests/MigrationTests.cs` (novo)

**Interfaces:**
- Produces: `bool ApiOperation.RequiresApproval`; coluna `api_operations.requires_approval`; `OperationResponse(..., string? UnsupportedReason, bool RequiresApproval)`.

- [ ] **Step 1: Testes de importação que falham**

Em `ApiImportTests.cs`, acrescentar `bool RequiresApproval` ao final do record `Op` e:

```csharp
private static string SpecWithMethod(string method, string operationId) =>
    """{"openapi":"3.0.0","info":{"title":"t","version":"1"},"paths":{"/p":{""" +
    "\"" + method + "\":{\"operationId\":\"" + operationId + "\",\"responses\":{\"200\":{\"description\":\"ok\"}}}}}}";

[Theory]
[InlineData("delete", true)]
[InlineData("get", false)]
[InlineData("post", false)]
[InlineData("put", false)]
[InlineData("patch", false)]
public async Task Import_NewOperation_RequiresApprovalOnlyForDelete(string method, bool expected)
{
    var (client, apiId) = await NewApiAsync();

    (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod(method, "op") })).EnsureSuccessStatusCode();

    (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBe(expected);
}

[Fact]
public async Task Reimport_MethodChangedToDelete_RequiresApproval()
{
    var (client, apiId) = await NewApiAsync();
    await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod("get", "op") });

    (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod("delete", "op") })).EnsureSuccessStatusCode();

    (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBeTrue();
}
```

- [ ] **Step 2: Teste da migration que falha**

`MigrationTests.cs` usa um banco próprio no container compartilhado, para não afetar os outros testes:

```csharp
using McpMaster.Api.Data;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class MigrationTests
{
    [Fact]
    public async Task AddRequiresApproval_MarksExistingDeleteOperations()
    {
        var connection = new NpgsqlConnectionStringBuilder(await SharedPostgresContainer.GetConnectionStringAsync())
        {
            Database = $"migration_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var db = new AppDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261108193313_Initial");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO api_sources (id, name, base_url, timeout_seconds, created_at)
            VALUES ('11111111-1111-1111-1111-111111111111', 'A', 'https://x.test', 30, now());
            INSERT INTO api_operations (id, api_source_id, operation_key, method, path_template, imported_name,
                input_schema_json, bindings_json, enabled, removed_from_spec)
            SELECT gen_random_uuid(), '11111111-1111-1111-1111-111111111111', m, m, '/p', m, '', '', false, false
            FROM unnest(ARRAY['DELETE', 'GET']) AS m;
            """);

        await migrator.MigrateAsync();

        var ops = await db.ApiOperations.AsNoTracking().ToListAsync();
        ops.Single(o => o.Method == "DELETE").RequiresApproval.ShouldBeTrue();
        ops.Single(o => o.Method == "GET").RequiresApproval.ShouldBeFalse();
    }
}
```

Se as opções do contexto em `Data/DataRegistration.cs` forem diferentes (naming convention), copiar as de lá.

- [ ] **Step 3: Rodar e ver falhar**

Run: `dotnet test backend/McpMaster.slnx`
Expected: falha de compilação, `ApiOperation` não tem `RequiresApproval`.

- [ ] **Step 4: Implementar**

- Adicionar `public bool RequiresApproval { get; set; }` em `ApiOperation`.
- Em `ApiImportService.ImportAsync`: operação nova recebe `RequiresApproval = p.Method == "DELETE"` (o parser já entrega o método em maiúsculas). Na atualização, **antes** de sobrescrever `op.Method`: `if (p.Method == "DELETE" && op.Method != "DELETE") op.RequiresApproval = true;`. Fora disso, não tocar no valor.
- Acrescentar `bool RequiresApproval` ao final de `OperationResponse` e passar `o.RequiresApproval` em `ToResponse`.

- [ ] **Step 5: Gerar a migration e adicionar o backfill**

Run (PowerShell): `$env:ASPNETCORE_ENVIRONMENT="Development"; dotnet ef migrations add AddRequiresApproval -p backend/src/McpMaster.Api -o Data/Migrations`

No `Up`, depois do `AddColumn` (default `false`):

```csharp
migrationBuilder.Sql("UPDATE api_operations SET requires_approval = TRUE WHERE method = 'DELETE';");
```

- [ ] **Step 6: Rodar e ver passar**

Run: `dotnet test backend/McpMaster.slnx`
Expected: todos passam, sem warnings.

- [ ] **Step 7: Commit**

`git commit -m "feat: operações DELETE passam a exigir autorização na importação"`

---

### Task 2: Alterar a escolha pela API

**Files:**
- Modify: `backend/src/McpMaster.Api/Apis/ApiDtos.cs`, `backend/src/McpMaster.Api/Apis/ApisRoutes.cs`
- Test: `backend/tests/McpMaster.IntegrationTests/ApiImportTests.cs`

**Interfaces:**
- Consumes: `ApiOperation.RequiresApproval`, helper de teste `SpecWithMethod(method, operationId)`.
- Produces: `PatchOperationRequest(bool? Enabled, string? CustomName, string? CustomDescription, bool? RequiresApproval)`.

- [ ] **Step 1: Teste que falha**

```csharp
[Fact]
public async Task PatchRequiresApproval_SurvivesOtherPatchesAndReimport()
{
    var (client, apiId) = await NewApiAsync();
    var spec = SpecWithMethod("delete", "op");
    await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = spec });
    var id = (await OpsAsync(client, apiId)).Single().Id;

    // Patch sem o campo mantém o valor.
    (await client.PatchAsJsonAsync($"/api/operations/{id}", new { enabled = true })).EnsureSuccessStatusCode();
    (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBeTrue();

    (await client.PatchAsJsonAsync($"/api/operations/{id}", new { requiresApproval = false })).EnsureSuccessStatusCode();
    (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = spec })).EnsureSuccessStatusCode();

    var after = (await OpsAsync(client, apiId)).Single();
    after.RequiresApproval.ShouldBeFalse();
    after.Enabled.ShouldBeTrue();
}
```

- [ ] **Step 2: Rodar e ver falhar**

Run: `dotnet test backend/McpMaster.slnx --filter PatchRequiresApproval`
Expected: FAIL, `RequiresApproval` continua `true`.

- [ ] **Step 3: Implementar**

Adicionar o parâmetro ao record e, no `MapPatch`, aplicar quando não for `null`, junto de `Enabled`.

- [ ] **Step 4: Rodar e ver passar**

Run: `dotnet test backend/McpMaster.slnx`
Expected: todos passam.

- [ ] **Step 5: Commit**

`git commit -m "feat: permite ligar e desligar a autorização por operação"`

---

### Task 3: Marcações no `tools/list`

**Files:**
- Modify: `backend/src/McpMaster.Api/Mcp/McpEndpoint.cs` (`ListToolsAsync`)
- Test: `backend/tests/McpMaster.IntegrationTests/McpEndpointTests.cs`

**Interfaces:**
- Consumes: `ApiOperation.RequiresApproval`.

- [ ] **Step 1: Testes que falham**

Em `SeedAsync`, adicionar o parâmetro `bool requiresApproval = false` e aplicá-lo na operação `active`.

```csharp
[Fact]
public async Task ListTools_RequiresApproval_MarksToolForClientConfirmation()
{
    var token = await SeedAsync(requiresApproval: true);
    await using var client = await ConnectAsync(token);

    var tool = (await client.ListToolsAsync()).ShouldHaveSingleItem().ProtocolTool;

    tool.Meta!["anthropic/requiresUserInteraction"]!.GetValueKind().ShouldBe(JsonValueKind.True);
    tool.Annotations!.DestructiveHint.ShouldBe(true);
    tool.Annotations.ReadOnlyHint.ShouldBe(false);
}

[Fact]
public async Task ListTools_WithoutApproval_HasNoMetaNorAnnotations()
{
    var token = await SeedAsync();
    await using var client = await ConnectAsync(token);

    var tool = (await client.ListToolsAsync()).ShouldHaveSingleItem().ProtocolTool;

    tool.Meta?.ContainsKey("anthropic/requiresUserInteraction").ShouldNotBe(true);
    tool.Annotations.ShouldBeNull();
}
```

Requer `using System.Text.Json;`.

- [ ] **Step 2: Rodar e ver falhar**

Run: `dotnet test backend/McpMaster.slnx --filter ListTools`
Expected: o primeiro teste novo falha com `Meta` nulo.

- [ ] **Step 3: Implementar**

Em `ListToolsAsync`, quando `op.RequiresApproval`: `Meta = new JsonObject { ["anthropic/requiresUserInteraction"] = true }` e `Annotations = new ToolAnnotations { DestructiveHint = true, ReadOnlyHint = false }`. Caso contrário, ambos `null`.

- [ ] **Step 4: Rodar e ver passar**

Run: `dotnet test backend/McpMaster.slnx`
Expected: todos passam.

- [ ] **Step 5: Commit**

`git commit -m "feat: tools marcadas pedem confirmação no cliente MCP"`

---

### Task 4: Controle no painel

**Files:**
- Modify: `frontend/src/pages/ApiDetail.jsx`
- Modify: `README.md`

**Interfaces:**
- Consumes: campo `requiresApproval` na operação e no `patchOperation(id, { requiresApproval })`.

- [ ] **Step 1: Adicionar a coluna**

Nova coluna `Pedir autorização`, última da tabela, com o `Toggle` existente:
`checked={op.requiresApproval}`, `disabled={patch.isPending}`, `label={`Pedir autorização para ${op.toolName}`}`, `onChange` chamando `patch.mutate({ requiresApproval: value })`. Ajustar o `colSpan` da linha de filtro vazio para 4.

- [ ] **Step 2: Documentar no README**

Um parágrafo curto: `DELETE` pede autorização por padrão; dá para mudar no painel; o Claude Code exige v2.1.199 ou superior; quem exibe a confirmação é o cliente; após mudar, reconectar o servidor no cliente para recarregar as tools.

- [ ] **Step 3: Verificar**

Run: `npm run build` em `frontend/`
Expected: build conclui sem erros.

Com Postgres e API rodando, abrir uma API com um `DELETE` no painel: o controle aparece ligado, desligar e recarregar a página mantém desligado.

- [ ] **Step 4: Commit**

`git commit -m "feat: controle de autorização por operação no painel"`
