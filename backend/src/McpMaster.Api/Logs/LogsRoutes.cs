using McpMaster.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Logs;

public sealed record LogSummaryResponse(long Id, DateTime At, string ServerSlug, string ToolName, int? StatusCode, int DurationMs, bool IsError);

public sealed record LogListResponse(int Total, IReadOnlyList<LogSummaryResponse> Items);

public sealed record LogDetailResponse(
    long Id, DateTime At, Guid? McpServerId, string ServerSlug, string ToolName, string ArgumentsJson,
    string? HttpMethod, string? Url, int? StatusCode, int DurationMs, bool IsError, string? ResponseExcerpt);

public static class LogsRoutes
{
    public static IEndpointRouteBuilder MapLogsRoutes(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/logs");

        group.MapGet("/", async (AppDbContext db, CancellationToken ct,
            Guid? serverId, string? tool, bool? errorsOnly, int page = 1, int pageSize = 50) =>
        {
            if (page < 1) return Results.BadRequest(new { error = "page deve ser maior ou igual a 1." });
            if (pageSize is < 1 or > 200) return Results.BadRequest(new { error = "pageSize deve estar entre 1 e 200." });

            var query = db.ToolCallLogs.AsNoTracking().AsQueryable();
            if (serverId is not null) query = query.Where(l => l.McpServerId == serverId);
            if (!string.IsNullOrWhiteSpace(tool)) query = query.Where(l => l.ToolName == tool);
            if (errorsOnly == true) query = query.Where(l => l.IsError);

            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(l => l.At).ThenByDescending(l => l.Id)
                .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize)
                .Select(l => new LogSummaryResponse(l.Id, l.At, l.ServerSlug, l.ToolName, l.StatusCode, l.DurationMs, l.IsError))
                .ToListAsync(ct);
            return Results.Ok(new LogListResponse(total, items));
        });

        group.MapGet("/{id:long}", async (long id, AppDbContext db, CancellationToken ct) =>
        {
            var log = await db.ToolCallLogs.AsNoTracking().Where(l => l.Id == id)
                .Select(l => new LogDetailResponse(l.Id, l.At, l.McpServerId, l.ServerSlug, l.ToolName, l.ArgumentsJson,
                    l.HttpMethod, l.Url, l.StatusCode, l.DurationMs, l.IsError, l.ResponseExcerpt))
                .SingleOrDefaultAsync(ct);
            return log is null ? Results.NotFound() : Results.Ok(log);
        });

        return app;
    }
}
