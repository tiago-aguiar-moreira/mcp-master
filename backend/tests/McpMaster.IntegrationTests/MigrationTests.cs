using McpMaster.Api.Data;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class MigrationTests
{
    [Fact]
    public async Task AddRequiresApproval_MarksExistingDeleteOperations()
    {
        // Banco próprio no container compartilhado, para não afetar os outros testes.
        var connection = new NpgsqlConnectionStringBuilder(await SharedPostgresContainer.GetConnectionStringAsync())
        {
            Database = $"migration_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var db = new AppDbContext(options);
        try
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261108193313_Initial");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO api_sources (id, name, base_url, timeout_seconds, created_at)
                VALUES ('11111111-1111-1111-1111-111111111111', 'A', 'https://x.test', 30, now());
                INSERT INTO api_operations (id, api_source_id, operation_key, method, path_template, imported_name,
                    input_schema_json, bindings_json, enabled, removed_from_spec)
                SELECT gen_random_uuid(), '11111111-1111-1111-1111-111111111111', m, m, '/p', m, '', '', false, false
                FROM unnest(ARRAY['DELETE', 'GET']) AS m;
                """);

            await migrator.MigrateAsync();

            var ops = await db.ApiOperations.AsNoTracking().ToListAsync();
            ops.Single(o => o.Method == "DELETE").RequiresApproval.ShouldBeTrue();
            ops.Single(o => o.Method == "GET").RequiresApproval.ShouldBeFalse();
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
