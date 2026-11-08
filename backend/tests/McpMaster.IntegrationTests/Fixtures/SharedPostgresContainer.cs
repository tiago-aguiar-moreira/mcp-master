using Testcontainers.PostgreSql;

namespace McpMaster.IntegrationTests.Fixtures;

/// <summary>
/// Um único container Postgres por processo de teste. Não é derrubado entre testes; o Ryuk
/// (reaper do Testcontainers) o remove quando o processo termina. O schema é aplicado pelo
/// próprio Program (MigrateAsync na subida).
/// </summary>
public static class SharedPostgresContainer
{
    private static readonly Lazy<Task<string>> ConnectionString = new(StartAsync);

    public static Task<string> GetConnectionStringAsync() => ConnectionString.Value;

    private static async Task<string> StartAsync()
    {
        var container = new PostgreSqlBuilder("postgres:16").Build();
        await container.StartAsync();
        return container.GetConnectionString();
    }
}
