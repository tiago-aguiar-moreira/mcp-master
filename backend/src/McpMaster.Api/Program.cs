using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using McpMaster.Api.Apis;
using McpMaster.Api.Auth;
using McpMaster.Api.Data;
using McpMaster.Api.Logs;
using McpMaster.Api.Mcp;
using McpMaster.Api.Servers;
using McpMaster.Api.Telemetry;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Em Production sem o guard completo a API ficaria aberta (Easy Auth em AllowAnonymous): falha na subida.
AuthOptions.EnsureConfiguredFor(builder.Environment, builder.Configuration);
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));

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
builder.Services.AddSingleton<LogRetentionService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<LogRetentionService>());
builder.Services.AddScoped<ToolExecutor>();
builder.Services.AddScoped<SpecFetcher>();
builder.Services.AddScoped<ApiImportService>();
builder.Services.AddScoped<ServerToolResolver>();

// Endpoint MCP stateless: servidor, instruções e tools são lidos do banco a cada requisição.
builder.Services.AddHttpContextAccessor();
builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "mcp-master", Version = "1.0.0" })
    .WithHttpTransport(o =>
    {
        o.Stateless = true;
        o.ConfigureSessionOptions = McpEndpoint.ConfigureSessionAsync;
    })
    .WithListToolsHandler(McpEndpoint.ListToolsAsync)
    .WithCallToolHandler(McpEndpoint.CallToolAsync);

// Telemetria opt-in: só liga quando a connection string do Application Insights existe.
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    // O processador vem antes do Azure Monitor para mascarar as URLs antes da exportação.
    builder.Services.AddOpenTelemetry()
        .WithTracing(tracing => tracing.AddProcessor(new TelemetryRedactionProcessor()).AddNpgsql())
        .UseAzureMonitor();
    // Erro de banco não leva o texto da exceção (que pode citar o que foi gravado) nem vira linha em AppExceptions.
    NpgsqlExceptionRedaction.Register();
}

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

// Antes de arquivos estáticos/fallback do SPA e das rotas: decide quem passa.
app.UseMiddleware<AccessGuardMiddleware>();

// Painel (SPA do frontend, gerado em wwwroot pelo build do Vite).
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => new { ok = true });
app.MapApisRoutes();
app.MapServersRoutes();
app.MapLogsRoutes();
// McpTokenFilter é a única barreira de /mcp/{slug} (404 servidor inexistente/desativado, 401 token).
app.MapMcp("/mcp/{slug}").AddEndpointFilter<IEndpointConventionBuilder, McpTokenFilter>();
// Stateless não tem stream SSE: o transporte exige então 405. Sem isto o GET caía no SPA (200 com HTML) e o cliente
// reconectava em loop. Vale para todo o /mcp e não passa pelo token: não lê nem revela nada sobre o servidor.
app.MapMethods("/mcp/{**path}", [HttpMethods.Get, HttpMethods.Head, HttpMethods.Delete], (HttpResponse response) =>
{
    response.Headers.Allow = HttpMethods.Post;
    return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
});

// /api desconhecida responde 404 (não o index.html); o resto cai no SPA (rotas do react-router).
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
