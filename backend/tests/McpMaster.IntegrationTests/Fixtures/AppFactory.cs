using McpMaster.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace McpMaster.IntegrationTests.Fixtures;

public class AppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public async Task InitializeAsync() => await SharedPostgresContainer.GetConnectionStringAsync();

    public new async Task DisposeAsync() => await base.DisposeAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // GetConnectionStringAsync() já foi aguardado em InitializeAsync; .Result só lê o valor resolvido.
        var connectionString = SharedPostgresContainer.GetConnectionStringAsync().Result;
        builder.UseSetting("ConnectionStrings:Database", connectionString);
        // O expurgo inicial do host de teste não pode apagar dados semeados com datas fixas.
        builder.UseSetting("LogRetention:InitialDelay", "1.00:00:00");
    }

    public async Task ResetDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE tool_call_logs, mcp_server_operations, mcp_servers, api_operations, api_sources RESTART IDENTITY CASCADE");
    }
}
