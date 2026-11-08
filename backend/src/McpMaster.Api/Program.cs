using System.Text.Json;
using System.Text.Json.Serialization;
using McpMaster.Api.Apis;
using McpMaster.Api.Data;
using McpMaster.Api.Logs;
using McpMaster.Api.Mcp;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAppDbContext(builder.Configuration);
builder.Services.AddDataProtection()
    .SetApplicationName("mcp-master")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddSingleton<ICredentialProtector, CredentialProtector>();
// Sem redirects: um redirect levaria o header de credencial (ex.: X-Api-Key) a outro host.
// O timeout por API é aplicado com CancelAfter, não pelo HttpClient.
foreach (var clientName in new[] { "spec", "downstream" })
{
    builder.Services.AddHttpClient(clientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
}

builder.Services.Configure<McpOptions>(builder.Configuration.GetSection("Mcp"));
builder.Services.AddSingleton<IToolCallLogWriter, ToolCallLogWriter>();
builder.Services.AddScoped<ToolExecutor>();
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
