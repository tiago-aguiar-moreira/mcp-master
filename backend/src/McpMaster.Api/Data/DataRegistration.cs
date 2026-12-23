using Microsoft.EntityFrameworkCore;

namespace McpMaster.Api.Data;

public static class DataRegistration
{
    public static IServiceCollection AddAppDbContext(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("ConnectionStrings:Database não configurada.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.ConfigureDataSource(source =>
                {
                    // Na telemetria: sem o evento de primeira resposta (uma linha de trace a mais por comando) e com um
                    // nome no lugar da connection string (host e usuário) como tag do data source.
                    source.ConfigureTracing(tracing => tracing.EnableFirstResponseEvent(false));
                    source.Name = "mcpmaster";
                }))
                .UseSnakeCaseNamingConvention());

        return services;
    }
}
