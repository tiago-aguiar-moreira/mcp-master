using McpMaster.Api.Data.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<ApiSource> ApiSources => Set<ApiSource>();
    public DbSet<ApiOperation> ApiOperations => Set<ApiOperation>();
    public DbSet<McpServer> McpServers => Set<McpServer>();
    public DbSet<McpServerOperation> McpServerOperations => Set<McpServerOperation>();
    public DbSet<ToolCallLog> ToolCallLogs => Set<ToolCallLog>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApiSource>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasMany(x => x.Operations).WithOne(x => x.ApiSource).HasForeignKey(x => x.ApiSourceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiOperation>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ApiSourceId, x.OperationKey }).IsUnique();
            e.Ignore(x => x.ToolName);
            e.Ignore(x => x.ToolDescription);
        });

        modelBuilder.Entity<McpServer>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasMany(x => x.Operations).WithOne().HasForeignKey(x => x.McpServerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<McpServerOperation>(e =>
        {
            e.HasKey(x => new { x.McpServerId, x.ApiOperationId });
            e.HasOne(x => x.ApiOperation).WithMany().HasForeignKey(x => x.ApiOperationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ToolCallLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.McpServerId, x.At });
            e.HasOne<McpServer>().WithMany().HasForeignKey(x => x.McpServerId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
