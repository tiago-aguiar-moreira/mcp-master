using System.Text.RegularExpressions;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace McpMaster.Api.Servers;

public static partial class ServersRoutes
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{1,47}\z")]
    private static partial Regex SlugPattern();

    public static IEndpointRouteBuilder MapServersRoutes(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/servers");

        group.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.McpServers.AsNoTracking().OrderBy(s => s.Name)
                .Select(s => new ServerSummaryResponse(s.Id, s.Slug, s.Name, s.Enabled, s.TokenHash != null, s.Operations.Count))
                .ToListAsync(ct)));

        group.MapPost("/", async (CreateServerRequest body, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name)) return Results.BadRequest(new { error = "Nome é obrigatório." });
            if (body.Slug is null || !SlugPattern().IsMatch(body.Slug))
                return Results.BadRequest(new { error = "Slug inválido: use 2 a 48 caracteres entre letras minúsculas, números e '-', começando com letra ou número." });
            if (await db.McpServers.AnyAsync(s => s.Slug == body.Slug, ct))
                return Results.Conflict(new { error = "Já existe um servidor com este slug." });

            var server = new McpServer
            {
                Id = Guid.NewGuid(),
                Slug = body.Slug,
                Name = body.Name.Trim(),
                Instructions = string.IsNullOrWhiteSpace(body.Instructions) ? null : body.Instructions,
                CreatedAt = DateTime.UtcNow
            };
            db.McpServers.Add(server);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Corrida: outro request criou o mesmo slug entre a checagem e o insert.
                return Results.Conflict(new { error = "Já existe um servidor com este slug." });
            }
            return Results.Created($"/api/servers/{server.Id}", ToResponse(server, []));
        });

        group.MapGet("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var server = await db.McpServers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct);
            if (server is null) return Results.NotFound();
            return Results.Ok(ToResponse(server, await OperationIdsAsync(db, id, ct)));
        });

        group.MapPut("/{id:guid}", async (Guid id, UpdateServerRequest body, AppDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name)) return Results.BadRequest(new { error = "Nome é obrigatório." });
            var server = await db.McpServers.SingleOrDefaultAsync(s => s.Id == id, ct);
            if (server is null) return Results.NotFound();
            server.Name = body.Name.Trim();
            server.Instructions = string.IsNullOrWhiteSpace(body.Instructions) ? null : body.Instructions;
            server.Enabled = body.Enabled;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(server, await OperationIdsAsync(db, id, ct)));
        });

        group.MapDelete("/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var server = await db.McpServers.SingleOrDefaultAsync(s => s.Id == id, ct);
            if (server is null) return Results.NotFound();
            db.McpServers.Remove(server);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPut("/{id:guid}/operations", async (Guid id, LinkOperationsRequest body, AppDbContext db, CancellationToken ct) =>
        {
            var server = await db.McpServers.Include(s => s.Operations).SingleOrDefaultAsync(s => s.Id == id, ct);
            if (server is null) return Results.NotFound();

            var ids = (body.OperationIds ?? []).Distinct().ToArray();
            var ops = await db.ApiOperations.AsNoTracking().Where(o => ids.Contains(o.Id))
                .Select(o => new { o.Id, Name = o.CustomName ?? o.ImportedName }).ToListAsync(ct);
            if (ops.Count != ids.Length)
                return Results.BadRequest(new { error = "Uma ou mais operações não existem." });

            var duplicated = ops.GroupBy(o => o.Name).Where(g => g.Count() > 1).Select(g => g.Key).Order().ToList();
            if (duplicated.Count > 0)
                return Results.Conflict(new { error = $"Nomes de ferramenta repetidos neste servidor: {string.Join(", ", duplicated)}" });

            // Diff: remove só os vínculos que saíram e adiciona só os novos (evita conflito de chave no tracker).
            server.Operations.RemoveAll(l => !ids.Contains(l.ApiOperationId));
            var existing = server.Operations.Select(l => l.ApiOperationId).ToHashSet();
            foreach (var opId in ids.Where(i => !existing.Contains(i)))
                server.Operations.Add(new McpServerOperation { McpServerId = id, ApiOperationId = opId });
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(server, ids));
        });

        group.MapPost("/{id:guid}/token", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var server = await db.McpServers.SingleOrDefaultAsync(s => s.Id == id, ct);
            if (server is null) return Results.NotFound();
            var token = TokenHasher.NewToken();
            server.TokenHash = TokenHasher.Hash(token);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new TokenResponse(token));
        });

        return app;
    }

    private static Task<Guid[]> OperationIdsAsync(AppDbContext db, Guid serverId, CancellationToken ct) =>
        db.McpServerOperations.AsNoTracking().Where(l => l.McpServerId == serverId)
            .Select(l => l.ApiOperationId).ToArrayAsync(ct);

    private static ServerResponse ToResponse(McpServer s, Guid[] operationIds) =>
        new(s.Id, s.Slug, s.Name, s.Instructions, s.Enabled, s.TokenHash is not null, operationIds);
}
