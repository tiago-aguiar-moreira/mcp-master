using McpMaster.Api.Data;
using McpMaster.Api.Servers;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Mcp;

/// <summary>
/// Única barreira de acesso a <c>/mcp/{slug}</c>: servidor inexistente ou desativado → 404;
/// sem <c>Authorization: Bearer</c> ou token cujo hash não confere → 401. Ambos sem corpo.
/// </summary>
public sealed class McpTokenFilter(AppDbContext db) : IEndpointFilter
{
    private const string BearerPrefix = "Bearer ";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var slug = http.GetRouteValue("slug") as string;
        if (string.IsNullOrEmpty(slug))
            return Results.NotFound();

        var server = await db.McpServers.AsNoTracking()
            .Where(s => s.Slug == slug && s.Enabled)
            .Select(s => new { s.TokenHash })
            .SingleOrDefaultAsync(http.RequestAborted);
        if (server is null)
            return Results.NotFound();

        var authorization = http.Request.Headers.Authorization.ToString();
        if (server.TokenHash is null
            || !authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            || !TokenHasher.Matches(authorization[BearerPrefix.Length..].Trim(), server.TokenHash))
            return Results.Unauthorized();

        return await next(context);
    }
}
