using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class DataModelTests(AppFactory factory) : IClassFixture<AppFactory>
{
    [Fact]
    public async Task CanPersistServerWithLinkedOperation()
    {
        _ = factory.Server;
        await factory.ResetDatabaseAsync();
        var serverId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var source = new ApiSource { Id = Guid.NewGuid(), Name = "Petstore", BaseUrl = "https://example.test", CreatedAt = DateTime.UtcNow };
            var operation = new ApiOperation
            {
                Id = Guid.NewGuid(),
                ApiSource = source,
                OperationKey = "listPets",
                Method = "GET",
                PathTemplate = "/pets",
                ImportedName = "listPets",
                InputSchemaJson = "{}",
                BindingsJson = "[]",
                Enabled = true,
            };
            var server = new McpServer { Id = serverId, Slug = "pets", Name = "Pets", CreatedAt = DateTime.UtcNow };
            server.Operations.Add(new McpServerOperation { McpServerId = serverId, ApiOperation = operation });
            db.Add(source);
            db.Add(server);
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var server = await db.McpServers.Include(s => s.Operations).ThenInclude(o => o.ApiOperation).SingleAsync(s => s.Id == serverId);
            server.Operations.Count.ShouldBe(1);
            var operation = server.Operations[0].ApiOperation;
            operation.CustomName.ShouldBeNull();
            operation.ToolName.ShouldBe(operation.ImportedName);
        }
    }

    [Fact]
    public async Task DeletingServer_KeepsLogsWithNullServerId()
    {
        _ = factory.Server;
        await factory.ResetDatabaseAsync();
        var serverId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.McpServers.Add(new McpServer { Id = serverId, Slug = "temp", Name = "Temp", CreatedAt = DateTime.UtcNow });
            db.ToolCallLogs.Add(new ToolCallLog
            {
                At = DateTime.UtcNow,
                McpServerId = serverId,
                ServerSlug = "temp",
                ToolName = "t",
                ArgumentsJson = "{}",
                DurationMs = 5,
            });
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.McpServers.Where(s => s.Id == serverId).ExecuteDeleteAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var log = await db.ToolCallLogs.SingleAsync();
            log.McpServerId.ShouldBeNull();
            log.ServerSlug.ShouldBe("temp");
        }
    }
}
