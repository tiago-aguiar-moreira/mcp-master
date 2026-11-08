using System.Text.Json;
using System.Text.Json.Serialization;
using McpMaster.Api.Apis;
using McpMaster.Api.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAppDbContext(builder.Configuration);
builder.Services.AddDataProtection()
    .SetApplicationName("mcp-master")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddSingleton<ICredentialProtector, CredentialProtector>();
builder.Services.AddHttpClient("spec");
builder.Services.AddScoped<SpecFetcher>();
builder.Services.AddScoped<ApiImportService>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});

var app = builder.Build();

// Uma única réplica: aplica as migrations na própria subida, sem job separado.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

app.MapGet("/api/health", () => new { ok = true });
app.MapApisRoutes();

app.Run();

public partial class Program;
