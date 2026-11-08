using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Mcp;

/// <summary>Lê do banco, a cada requisição, o servidor ativo de um slug e suas tools expostas.</summary>
public sealed class ServerToolResolver(AppDbContext db)
{
    public async Task<(McpServer? Server, IReadOnlyList<ApiOperation> Tools)> GetToolsAsync(string slug, CancellationToken ct)
    {
        var server = await db.McpServers.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Slug == slug && s.Enabled, ct);
        if (server is null)
            return (null, []);

        var tools = await db.ApiOperations.AsNoTracking()
            .Include(o => o.ApiSource)
            .Where(o => o.Enabled && !o.RemovedFromSpec && o.UnsupportedReason == null)
            .Where(o => db.McpServerOperations.Any(l => l.McpServerId == server.Id && l.ApiOperationId == o.Id))
            .ToListAsync(ct);

        // ToolName é calculado (CustomName ?? ImportedName), por isso a ordenação é em memória.
        return (server, tools.OrderBy(o => o.ToolName, StringComparer.Ordinal).ToList());
    }
}
