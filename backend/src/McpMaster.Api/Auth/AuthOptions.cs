namespace McpMaster.Api.Auth;

/// <summary>
/// Seção "Auth". Desligado no local e nos testes; no Azure o Easy Auth deixa passar anônimo e
/// quem decide o acesso é o <see cref="AccessGuardMiddleware"/>.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public bool Enabled { get; set; }

    /// <summary>Object ID (Entra) do dono: o único usuário com sessão Easy Auth que entra.</summary>
    public string OwnerObjectId { get; set; } = "";

    /// <summary>
    /// Em Production o Easy Auth está em AllowAnonymous: sem o guard completo, a API ficaria aberta. Falha na subida.
    /// </summary>
    public static void EnsureConfiguredFor(IHostEnvironment environment, IConfiguration configuration)
    {
        if (!environment.IsProduction()) return;
        var auth = configuration.GetSection(SectionName).Get<AuthOptions>() ?? new AuthOptions();
        if (!auth.Enabled || string.IsNullOrWhiteSpace(auth.OwnerObjectId))
            throw new InvalidOperationException(
                "Auth incompleto em Production: Auth:Enabled=true e Auth:OwnerObjectId são obrigatórios.");
    }
}
