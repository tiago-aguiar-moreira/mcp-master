using Microsoft.Extensions.Options;

namespace McpMaster.Api.Auth;

/// <summary>
/// Libera a requisição para a sessão Easy Auth do dono; o resto recebe 401 (API) ou vai para o login (SPA).
/// O header X-MS-CLIENT-PRINCIPAL-ID só é confiável atrás do Easy Auth, que o sobrescreve na entrada.
/// Health é público e /mcp/* tem o próprio filtro de token.
/// </summary>
public sealed class AccessGuardMiddleware(RequestDelegate next, IOptionsMonitor<AuthOptions> options)
{
    public const string PrincipalIdHeader = "X-MS-CLIENT-PRINCIPAL-ID";

    public async Task InvokeAsync(HttpContext context)
    {
        var auth = options.CurrentValue;
        if (!auth.Enabled || IsPublic(context.Request.Path) || IsOwner(context.Request, auth))
        {
            await next(context);
            return;
        }

        var path = context.Request.Path;
        if (path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Não autenticado" });
            return;
        }

        // "//host" viraria um redirect protocol-relative: o destino sempre começa com uma única "/".
        var local = "/" + $"{context.Request.PathBase}{path}".TrimStart('/');
        var target = Uri.EscapeDataString($"{local}{context.Request.QueryString}");
        context.Response.Redirect($"/.auth/login/aad?post_login_redirect_uri={target}");
    }

    private static bool IsPublic(PathString path) =>
        path.Equals("/api/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase);

    private static bool IsOwner(HttpRequest request, AuthOptions auth) =>
        auth.OwnerObjectId.Length > 0
        && string.Equals(request.Headers[PrincipalIdHeader].ToString(), auth.OwnerObjectId, StringComparison.OrdinalIgnoreCase);
}
