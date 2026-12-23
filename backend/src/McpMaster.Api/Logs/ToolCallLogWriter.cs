using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using Npgsql;

namespace McpMaster.Api.Logs;

public interface IToolCallLogWriter
{
    /// <summary>Grava o registro da chamada. Nunca propaga exceção.</summary>
    Task WriteAsync(ToolCallLog entry, CancellationToken ct);
}

/// <summary>Grava em escopo próprio, sem compartilhar o DbContext do chamador.</summary>
public sealed class ToolCallLogWriter(IServiceScopeFactory scopeFactory, ILogger<ToolCallLogWriter> logger) : IToolCallLogWriter
{
    public async Task WriteAsync(ToolCallLog entry, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ToolCallLogs.Add(entry);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // Sem a exceção: a do Postgres pode citar o que seria gravado (argumentos e resposta), e os logs são exportados.
            logger.LogError("Falha ao gravar o log da chamada da tool {ToolName}: {ErrorType} {SqlState}",
                entry.ToolName, ex.GetType().Name, (ex.InnerException as PostgresException)?.SqlState);
        }
    }
}
