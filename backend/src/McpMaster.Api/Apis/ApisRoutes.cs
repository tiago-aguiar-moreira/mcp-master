using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Apis;

public static class ApisRoutes
{
    public static IEndpointRouteBuilder MapApisRoutes(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/apis");

        group.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
        {
            var apis = await db.ApiSources.AsNoTracking().OrderBy(a => a.Name)
                .Select(a => new
                {
                    Api = a,
                    Total = a.Operations.Count,
                    Enabled = a.Operations.Count(o => o.Enabled)
                }).ToListAsync(ct);
            return apis.Select(x => ToResponse(x.Api, x.Total, x.Enabled));
        });

        group.MapPost("/", async (ApiRequest body, AppDbContext db, ICredentialProtector protector, CancellationToken ct) =>
        {
            if (Validate(body) is { } error) return Results.BadRequest(new { error });
            var api = new ApiSource { Id = Guid.NewGuid(), CreatedAt = DateTime.UtcNow };
            Apply(api, body, protector);
            db.ApiSources.Add(api);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/apis/{api.Id}", ToResponse(api, 0, 0));
        });

        group.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var api = await db.ApiSources.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
            if (api is null) return Results.NotFound();
            return Results.Ok(await WithCountsAsync(db, api, ct));
        });

        group.MapPut("/{id:guid}", async (Guid id, ApiRequest body, AppDbContext db, ICredentialProtector protector, CancellationToken ct) =>
        {
            if (Validate(body) is { } error) return Results.BadRequest(new { error });
            var api = await db.ApiSources.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (api is null) return Results.NotFound();
            Apply(api, body, protector);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await WithCountsAsync(db, api, ct));
        });

        group.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var api = await db.ApiSources.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (api is null) return Results.NotFound();
            db.ApiSources.Remove(api);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPost("/{id:guid}/import", async (Guid id, [FromBody] ImportRequest? body, AppDbContext db,
            SpecFetcher fetcher, ApiImportService importer, CancellationToken ct) =>
        {
            var api = await db.ApiSources.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
            if (api is null) return Results.NotFound();
            try
            {
                var json = string.IsNullOrWhiteSpace(body?.SpecJson) ? await fetcher.FetchAsync(api, ct) : body.SpecJson;
                return Results.Ok(await importer.ImportAsync(id, json, ct));
            }
            catch (Exception ex) when (ex is OpenApiParseException or SpecFetchException)
            {
                return Results.UnprocessableEntity(new { error = ex.Message });
            }
        });

        group.MapGet("/{id:guid}/operations", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            if (!await db.ApiSources.AnyAsync(a => a.Id == id, ct)) return Results.NotFound();
            var ops = await db.ApiOperations.AsNoTracking().Where(o => o.ApiSourceId == id)
                .OrderBy(o => o.PathTemplate).ThenBy(o => o.Method).ToListAsync(ct);
            return Results.Ok(ops.Select(ToResponse));
        });

        app.MapPatch("/api/operations/{id:guid}", async (Guid id, PatchOperationRequest body, AppDbContext db, CancellationToken ct) =>
        {
            var op = await db.ApiOperations.SingleOrDefaultAsync(o => o.Id == id, ct);
            if (op is null) return Results.NotFound();

            if (!string.IsNullOrEmpty(body.CustomName) && !ToolNames.Valid.IsMatch(body.CustomName))
                return Results.BadRequest(new { error = "Nome de tool inválido: use 1 a 64 caracteres entre letras, números, '_' e '-'." });
            if (body.Enabled == true && (op.RemovedFromSpec || op.UnsupportedReason is not null))
                return Results.Conflict(new
                {
                    error = op.RemovedFromSpec
                        ? "A operação foi removida da spec e não pode ser habilitada."
                        : "A operação não é suportada e não pode ser habilitada."
                });

            // Nome efetivo resultante: "" volta ao nome importado; null mantém (sem checagem).
            if (body.CustomName is not null)
            {
                var newName = body.CustomName == "" ? op.ImportedName : body.CustomName;
                // Colisão com outra operação vinculada a qualquer servidor em que esta também esteja.
                var collides = await db.McpServerOperations.AnyAsync(l =>
                    l.ApiOperationId != id
                    && (l.ApiOperation.CustomName ?? l.ApiOperation.ImportedName) == newName
                    && db.McpServerOperations.Any(mine => mine.ApiOperationId == id && mine.McpServerId == l.McpServerId), ct);
                if (collides)
                    return Results.Conflict(new { error = $"Já existe uma ferramenta chamada '{newName}' em um servidor que usa esta operação." });
            }

            // null = mantém; "" = limpa.
            if (body.CustomName is not null) op.CustomName = body.CustomName == "" ? null : body.CustomName;
            if (body.CustomDescription is not null) op.CustomDescription = body.CustomDescription == "" ? null : body.CustomDescription;
            if (body.Enabled is { } enabled) op.Enabled = enabled;
            if (body.RequiresApproval is { } requiresApproval) op.RequiresApproval = requiresApproval;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(op));
        });

        return app;
    }

    private static string? Validate(ApiRequest body)
    {
        if (string.IsNullOrWhiteSpace(body.Name)) return "Nome é obrigatório.";
        if (!IsHttpUrl(body.BaseUrl)) return "baseUrl deve ser uma URL absoluta http ou https.";
        if (!string.IsNullOrWhiteSpace(body.SpecUrl) && !IsHttpUrl(body.SpecUrl)) return "specUrl deve ser uma URL absoluta http ou https.";
        if (body.TimeoutSeconds is < 1 or > 300) return "timeoutSeconds deve estar entre 1 e 300.";
        if (!string.IsNullOrWhiteSpace(body.CredentialHeaderName)
            && !HeaderToken.IsMatch(body.CredentialHeaderName.Trim()))
            return "Nome de header de credencial inválido.";
        return null;
    }

    // RFC 7230 tchar.
    private static readonly System.Text.RegularExpressions.Regex HeaderToken =
        new(@"^[!#$%&'*+\-.^_`|~0-9A-Za-z]+\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private static void Apply(ApiSource api, ApiRequest body, ICredentialProtector protector)
    {
        api.Name = body.Name!.Trim();
        api.BaseUrl = body.BaseUrl!.Trim();
        api.SpecUrl = string.IsNullOrWhiteSpace(body.SpecUrl) ? null : body.SpecUrl.Trim();
        api.CredentialHeaderName = string.IsNullOrWhiteSpace(body.CredentialHeaderName) ? null : body.CredentialHeaderName.Trim();
        api.TimeoutSeconds = body.TimeoutSeconds ?? api.TimeoutSeconds;
        // null = mantém; "" = remove; valor = substitui.
        if (body.CredentialValue is not null)
            api.CredentialValueProtected = body.CredentialValue == "" ? null : protector.Protect(body.CredentialValue);
    }

    private static async Task<ApiResponse> WithCountsAsync(AppDbContext db, ApiSource api, CancellationToken ct)
    {
        var total = await db.ApiOperations.CountAsync(o => o.ApiSourceId == api.Id, ct);
        var enabled = await db.ApiOperations.CountAsync(o => o.ApiSourceId == api.Id && o.Enabled, ct);
        return ToResponse(api, total, enabled);
    }

    private static ApiResponse ToResponse(ApiSource a, int total, int enabled) =>
        new(a.Id, a.Name, a.BaseUrl, a.SpecUrl, a.CredentialValueProtected is not null, a.CredentialHeaderName,
            a.TimeoutSeconds, a.LastImportedAt, total, enabled);

    private static OperationResponse ToResponse(ApiOperation o) =>
        new(o.Id, o.OperationKey, o.Method, o.PathTemplate, o.ToolName, o.ToolDescription, o.ImportedName,
            o.ImportedDescription, o.CustomName, o.CustomDescription, o.Enabled, o.RemovedFromSpec, o.UnsupportedReason, o.RequiresApproval);
}
