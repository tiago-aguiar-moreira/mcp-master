using McpMaster.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Logs;

/// <summary>Apaga logs de chamadas com mais de 30 dias, a cada 6 horas (primeira execução após o primeiro intervalo).</summary>
public sealed class LogRetentionService(IServiceScopeFactory scopeFactory, ILogger<LogRetentionService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    public const int RetentionDays = 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var deleted = await PurgeAsync(DateTime.UtcNow, stoppingToken);
                    if (deleted > 0) logger.LogInformation("Retenção de logs: {Count} registro(s) removido(s)", deleted);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Falha ao expurgar logs antigos");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public async Task<int> PurgeAsync(DateTime utcNow, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = utcNow.AddDays(-RetentionDays);
        return await db.ToolCallLogs.Where(l => l.At < cutoff).ExecuteDeleteAsync(ct);
    }
}
