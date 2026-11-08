using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Logs;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class LogsTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private static ToolCallLog Log(DateTime at, string slug = "srv", string tool = "t", bool isError = false, Guid? serverId = null) => new()
    {
        At = at, McpServerId = serverId, ServerSlug = slug, ToolName = tool, ArgumentsJson = "{\"a\":1}",
        HttpMethod = "GET", Url = "https://example.com/x", StatusCode = isError ? 500 : 200,
        DurationMs = 12, IsError = isError, ResponseExcerpt = "ok"
    };

    private async Task SeedAsync(params ToolCallLog[] logs)
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ToolCallLogs.AddRange(logs);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task List_FiltersByServerToolAndErrors()
    {
        await factory.ResetDatabaseAsync();
        var serverId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.McpServers.Add(new McpServer { Id = serverId, Slug = "a-srv", Name = "A", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var now = DateTime.UtcNow;
            db.ToolCallLogs.AddRange(
                Log(now, "a-srv", "get_x", false, serverId),
                Log(now.AddSeconds(-1), "a-srv", "get_x", true, serverId),
                Log(now.AddSeconds(-2), "a-srv", "other", true, serverId),
                Log(now.AddSeconds(-3), "b-srv", "get_x", true));
            await db.SaveChangesAsync();
        }
        var client = factory.CreateClient();

        var byServer = await client.GetFromJsonAsync<JsonElement>($"/api/logs?serverId={serverId}");
        byServer.GetProperty("total").GetInt32().ShouldBe(3);

        var byTool = await client.GetFromJsonAsync<JsonElement>($"/api/logs?serverId={serverId}&tool=get_x");
        byTool.GetProperty("total").GetInt32().ShouldBe(2);

        var errors = await client.GetFromJsonAsync<JsonElement>($"/api/logs?serverId={serverId}&tool=get_x&errorsOnly=true");
        errors.GetProperty("total").GetInt32().ShouldBe(1);
        var item = errors.GetProperty("items")[0];
        item.GetProperty("serverSlug").GetString().ShouldBe("a-srv");
        item.GetProperty("isError").GetBoolean().ShouldBeTrue();
        item.GetProperty("statusCode").GetInt32().ShouldBe(500);
    }

    [Fact]
    public async Task List_IsPaginatedNewestFirst()
    {
        var now = DateTime.UtcNow;
        await SeedAsync(Enumerable.Range(0, 5).Select(i => Log(now.AddMinutes(-i), tool: $"t{i}")).ToArray());
        var client = factory.CreateClient();

        var page2 = await client.GetFromJsonAsync<JsonElement>("/api/logs?page=2&pageSize=2");

        page2.GetProperty("total").GetInt32().ShouldBe(5);
        page2.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("toolName").GetString())
            .ShouldBe(["t2", "t3"]);

        (await client.GetAsync("/api/logs?pageSize=201")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/logs?pageSize=0")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/logs?page=0")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_ReturnsDetail()
    {
        await SeedAsync(Log(DateTime.UtcNow, tool: "detail", isError: true));
        var client = factory.CreateClient();
        var list = await client.GetFromJsonAsync<JsonElement>("/api/logs");
        var id = list.GetProperty("items")[0].GetProperty("id").GetInt64();

        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/logs/{id}");

        detail.GetProperty("toolName").GetString().ShouldBe("detail");
        detail.GetProperty("argumentsJson").GetString().ShouldBe("{\"a\":1}");
        detail.GetProperty("url").GetString().ShouldBe("https://example.com/x");
        detail.GetProperty("httpMethod").GetString().ShouldBe("GET");
        detail.GetProperty("responseExcerpt").GetString().ShouldBe("ok");
        (await client.GetAsync("/api/logs/999999")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Purge_DeletesOnlyOlderThan30Days()
    {
        var now = new DateTime(2026, 6, 30, 12, 0, 0, DateTimeKind.Utc);
        await SeedAsync(
            Log(now.AddDays(-31), tool: "old"),
            Log(now.AddDays(-30).AddMinutes(-1), tool: "old2"),
            Log(now.AddDays(-29), tool: "recent"),
            Log(now, tool: "new"));
        var service = factory.Services.GetRequiredService<LogRetentionService>();

        var deleted = await service.PurgeAsync(now, CancellationToken.None);

        deleted.ShouldBe(2);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ToolCallLogs.Select(l => l.ToolName).OrderBy(n => n).ToListAsync()).ShouldBe(["new", "recent"]);
    }

    [Fact]
    public async Task ExecuteAsync_RunsPurgeShortlyAfterStart()
    {
        await SeedAsync(Log(DateTime.UtcNow.AddDays(-40), tool: "old"), Log(DateTime.UtcNow, tool: "new"));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LogRetention:InitialDelay"] = "00:00:00.050" }).Build();
        var service = new LogRetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<LogRetentionService>.Instance);

        await service.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            var names = new List<string>();
            while (DateTime.UtcNow < deadline)
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                names = await db.ToolCallLogs.Select(l => l.ToolName).ToListAsync();
                if (names.Count == 1) break;
                await Task.Delay(50);
            }
            names.ShouldBe(["new"]);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }
}
