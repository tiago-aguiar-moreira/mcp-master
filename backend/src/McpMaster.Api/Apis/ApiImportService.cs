using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Apis;

public sealed record ImportSummary(int Added, int Updated, int Removed, int Unchanged);

public sealed class ApiImportService(AppDbContext db)
{
    /// <summary>
    /// Importa/reimporta as operações do spec, mesclando por <c>OperationKey</c>. Lança
    /// <see cref="OpenApiParseException"/> para spec inválido ou com operationId repetido.
    /// </summary>
    public async Task<ImportSummary> ImportAsync(Guid apiId, string specJson, CancellationToken ct)
    {
        var api = await db.ApiSources.Include(a => a.Operations).SingleOrDefaultAsync(a => a.Id == apiId, ct)
                  ?? throw new InvalidOperationException($"API {apiId} não encontrada.");

        var parsed = OpenApiSpecParser.Parse(specJson);

        var duplicated = parsed.GroupBy(p => p.OperationKey).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicated.Count > 0)
            throw new OpenApiParseException($"operationId repetido na spec: {string.Join(", ", duplicated)}");

        var existing = api.Operations.ToDictionary(o => o.OperationKey);
        int added = 0, updated = 0, removed = 0, unchanged = 0;

        foreach (var p in parsed)
        {
            var name = ImportedNameFor(p);
            var bindings = BindingsSerializer.Serialize(p.Bindings);

            if (!existing.TryGetValue(p.OperationKey, out var op))
            {
                db.ApiOperations.Add(new ApiOperation
                {
                    Id = Guid.NewGuid(),
                    ApiSourceId = api.Id,
                    OperationKey = p.OperationKey,
                    Method = p.Method,
                    PathTemplate = p.PathTemplate,
                    ImportedName = name,
                    ImportedDescription = p.Description,
                    InputSchemaJson = p.InputSchemaJson,
                    BindingsJson = bindings,
                    UnsupportedReason = p.UnsupportedReason,
                    Enabled = false,
                    RequiresApproval = p.Method == "DELETE",
                    RemovedFromSpec = false
                });
                added++;
                continue;
            }

            var changed = op.Method != p.Method || op.PathTemplate != p.PathTemplate || op.ImportedName != name
                          || op.ImportedDescription != p.Description || op.InputSchemaJson != p.InputSchemaJson
                          || op.BindingsJson != bindings || op.UnsupportedReason != p.UnsupportedReason
                          || op.RemovedFromSpec;

            // A escolha do usuário é preservada; só uma operação que vira DELETE volta a pedir autorização.
            if (p.Method == "DELETE" && op.Method != "DELETE") op.RequiresApproval = true;

            op.Method = p.Method;
            op.PathTemplate = p.PathTemplate;
            op.ImportedName = name;
            op.ImportedDescription = p.Description;
            op.InputSchemaJson = p.InputSchemaJson;
            op.BindingsJson = bindings;
            op.UnsupportedReason = p.UnsupportedReason;
            op.RemovedFromSpec = false;
            if (p.UnsupportedReason is not null && op.Enabled)
            {
                op.Enabled = false;
                changed = true;
            }

            if (changed) updated++; else unchanged++;
        }

        var keys = parsed.Select(p => p.OperationKey).ToHashSet();
        foreach (var op in existing.Values.Where(o => !keys.Contains(o.OperationKey)))
        {
            if (!op.RemovedFromSpec) removed++;
            op.RemovedFromSpec = true;
            op.Enabled = false;
        }

        api.LastImportedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return new ImportSummary(added, updated, removed, unchanged);
    }

    private static string ImportedNameFor(ParsedOperation p)
    {
        if (!string.IsNullOrEmpty(p.SuggestedName) && ToolNames.Valid.IsMatch(p.SuggestedName))
            return p.SuggestedName;
        return ToolNames.Sanitize($"{p.Method.ToLowerInvariant()}_{p.PathTemplate}");
    }
}
