using McpMaster.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Logs;

/// <summary>
/// Apaga logs de chamadas com mais de 30 dias: uma vez logo após a subida (atraso inicial configurável em
/// LogRetention:InitialDelay, padrão 1 min, para não competir com as migrations) e depois a cada 6 horas.
/// A execução inicial importa porque a réplica pode escalar a zero e nunca viver 6 h.
/// </summary>
public sealed class LogRetentionService(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<LogRetentionService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMinutes(1);
    public const int RetentionDays = 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var initialDelay = configuration.GetValue<TimeSpan?>("LogRetention:InitialDelay") ?? DefaultInitialDelay;
        try
        {
            await Task.Delay(initialDelay, stoppingToken);
            await TryPurgeAsync(stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await TryPurgeAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task TryPurgeAsync(CancellationToken ct)
    {
        try
        {
            var deleted = await PurgeAsync(DateTime.UtcNow, ct);
            if (deleted > 0) logger.LogInformation("Retenção de logs: {Count} registro(s) removido(s)", deleted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Falha ao expurgar logs antigos");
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
