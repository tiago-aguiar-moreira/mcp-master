using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using McpMaster.Api.Apis;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Servers;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class TelemetryStartupTests(AppFactory factory, TelemetryAppFactory telemetry)
    : IClassFixture<AppFactory>, IClassFixture<TelemetryAppFactory>
{
    [Fact]
    public async Task Without_connection_string_telemetry_is_off_and_app_starts()
    {
        factory.Services.GetService<TracerProvider>().ShouldBeNull();

        var response = await factory.CreateClient().GetAsync("/api/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Os logs vão para o AppTraces e o AppExceptions: URL de saída e texto de erro do banco ficam de fora.
    [Theory]
    [InlineData("System.Net.Http.HttpClient.downstream.LogicalHandler", LogLevel.Information)]
    [InlineData("System.Net.Http.HttpClient.spec.ClientHandler", LogLevel.Information)]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information)]
    [InlineData("Microsoft.EntityFrameworkCore.Update", LogLevel.Error)]
    public void Noisy_or_sensitive_logs_are_off(string category, LogLevel level)
    {
        // Só um provedor sem regra própria, como o do Azure Monitor.
        using var host = factory.WithWebHostBuilder(b => b.ConfigureLogging(logging => logging.ClearProviders().AddConsole()));
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        logger.IsEnabled(level).ShouldBeFalse();
    }

    [Fact]
    public async Task With_connection_string_database_commands_and_redacted_urls_are_traced()
    {
        telemetry.Services.GetService<TracerProvider>().ShouldNotBeNull();
        (await telemetry.CreateClient().GetAsync("/api/servers?probe=ana@x.com")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var request = await WaitForAsync(a => a.Kind == ActivityKind.Server && (a.GetTagItem("url.path") as string) == "/api/servers");

        request.GetTagItem("url.query").ShouldBe("?probe=***");
        foreach (var tag in new[] { "url.path", "url.full", "url.query", "http.target", "http.url" })
            (request.GetTagItem(tag) as string ?? "").ShouldNotContain("ana");
        telemetry.Captured.ShouldContain(a => a.Source.Name == "Npgsql" && a.TraceId == request.TraceId);
    }

    [Fact]
    public async Task Failed_database_command_exports_neither_the_payload_nor_an_exception()
    {
        using var scope = telemetry.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var parent = new Activity("teste").Start();

        // JSON inválido: o Postgres cita o valor recebido no `Where` do erro.
        var payload = "{\"email\": \"fulana@exemplo.com\", x";
        var error = await Should.ThrowAsync<PostgresException>(
            () => db.Database.ExecuteSqlInterpolatedAsync($"SELECT CAST({payload} AS jsonb)"));

        error.Where.ShouldNotBeNull().ShouldContain("fulana@exemplo.com");
        var command = telemetry.Captured.Single(a => a.Source.Name == "Npgsql" && a.TraceId == parent.TraceId && a.Status == ActivityStatusCode.Error);
        command.GetTagItem("db.response.status_code").ShouldBe(error.SqlState);
        command.GetTagItem("db.npgsql.data_source").ShouldBe("mcpmaster");
        Texts(command).ShouldAllBe(value => !value.Contains("fulana", StringComparison.OrdinalIgnoreCase));
        var exception = command.Events.ShouldHaveSingleItem();
        exception.Name.ShouldBe("exception");
        exception.Tags.Single(t => t.Key == "exception.message").Value.ShouldBe("");
        exception.Tags.Single(t => t.Key == "exception.stacktrace").Value.ShouldBe("");
    }

    [Fact]
    public async Task Outbound_tool_calls_do_not_export_personal_data()
    {
        await using var fake = await StartFakeApiAsync();
        var token = await SeedAsync(fake.Urls.First());
        telemetry.Captured.Clear();
        telemetry.Logs.Clear();

        var http = telemetry.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/mcp/crm"), TransportMode = HttpTransportMode.StreamableHttp },
            http);
        await using var client = await McpClient.CreateAsync(transport);

        Task Call(string tool, params (string Name, string Value)[] args) =>
            client.CallToolAsync(tool, args.ToDictionary(a => a.Name, a => (object?)a.Value)).AsTask();

        // O caso do CRM: e-mail no caminho, nome na query.
        await Call("get_contact", ("email", "ana@x.com"), ("q", "Ana"));
        // Dado pessoal no caminho sem "@".
        await Call("get_person", ("name", "Beltrana Zq"), ("q", "+5511987654321"));
        // Falhas: 4xx e 5xx com o dado no corpo, tempo esgotado, argumento ausente, header inválido, sem conexão,
        // resposta que o banco recusa gravar (byte nulo) e tool inexistente.
        await Call("get_status", ("code", "404"));
        await Call("get_status", ("code", "500"));
        await Call("get_slow", ("q", "Ana"));
        await Call("get_contact");
        await Call("get_header", ("X-Note", "Beltrana Zq\r\nx"));
        await Call("get_unreachable", ("name", "Beltrana Zq"), ("q", "Ana"));
        await Call("get_nul");
        await Call("tool_inexistente", ("q", "Ana"));
        // Argumentos em formato inválido no protocolo.
        using var invalid = new HttpRequestMessage(HttpMethod.Post, "/mcp/crm")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"get_contact","arguments":"Beltrana Zq"}}""",
                Encoding.UTF8, "application/json")
        };
        invalid.Headers.Accept.ParseAdd("application/json");
        invalid.Headers.Accept.ParseAdd("text/event-stream");
        invalid.Headers.Authorization = new("Bearer", token);
        await (await http.SendAsync(invalid)).Content.ReadAsStringAsync();

        // Cada chamada que sai do servidor vira uma dependência (get_contact e get_header sem envio ficam de fora).
        await WaitForAsync(_ => telemetry.Captured.Count(a => a.Kind == ActivityKind.Client && a.Source.Name == "System.Net.Http") >= 7);
        var outbound = telemetry.Captured.Where(a => a.Kind == ActivityKind.Client && a.Source.Name == "System.Net.Http").ToList();
        var urls = outbound.Select(a => a.GetTagItem("url.full") as string ?? "").ToList();
        urls.ShouldContain(u => u.EndsWith("/api/contacts/***?q=***"));
        urls.ShouldContain(u => u.EndsWith("/api/people/***?q=***"));
        foreach (var value in outbound.SelectMany(Texts))
            value.ShouldNotContain("ana", Case.Insensitive);

        string[] secrets = ["ana@x.com", "ana%40x.com", "=Ana", "Beltrana", "5511987654321", token, "chave-secreta-zq"];
        // A API falsa roda no mesmo processo: as requisições que ela recebe não são telemetria do MCP Master.
        var own = telemetry.Captured.Where(a => a.Kind != ActivityKind.Server || (a.GetTagItem("url.path") as string) == "/mcp/crm");
        var exported = own.SelectMany(Texts).Concat(telemetry.Logs).ToList();
        foreach (var secret in secrets)
            exported.Where(v => v.Contains(secret, StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty(secret);
        // Os logs de falha continuam chegando, só sem o conteúdo.
        telemetry.Logs.ShouldContain(l => l.Contains("Falha ao gravar o log da chamada da tool get_nul"));
    }

    private static IEnumerable<string> Texts(Activity activity) => activity.TagObjects
        .Concat(activity.Events.SelectMany(e => e.Tags))
        .Select(t => t.Value?.ToString() ?? "")
        .Append(activity.StatusDescription ?? "")
        .Append(activity.DisplayName);

    private async Task<Activity> WaitForAsync(Func<Activity, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (telemetry.Captured.FirstOrDefault(predicate) is { } found) return found;
            await Task.Delay(50);
        }
        throw new ShouldAssertException("A atividade esperada não apareceu.");
    }

    private static async Task<WebApplication> StartFakeApiAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapGet("/api/contacts/{email}", () => Results.Json(new { name = "Beltrana Zq", email = "ana@x.com" }));
        app.MapGet("/api/people/{name}", () => Results.Text("Beltrana Zq"));
        app.MapGet("/api/status/{code:int}", (int code) => Results.Text("contato Beltrana Zq ana@x.com", statusCode: code));
        app.MapGet("/api/slow", async (CancellationToken ct) => await Task.Delay(TimeSpan.FromSeconds(10), ct));
        app.MapGet("/api/header", () => "ok");
        app.MapGet("/api/nul", () => Results.Text("Beltrana Zq\0"));
        await app.StartAsync();
        return app;
    }

    private async Task<string> SeedAsync(string baseUrl)
    {
        await telemetry.ResetDatabaseAsync();
        using var scope = telemetry.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<ICredentialProtector>();

        ApiSource Source(string name, string url) => new()
        {
            Id = Guid.NewGuid(), Name = name, BaseUrl = url, TimeoutSeconds = 1, CreatedAt = DateTime.UtcNow,
            CredentialHeaderName = "X-Api-Key", CredentialValueProtected = protector.Protect("chave-secreta-zq")
        };
        var crm = Source("CRM", baseUrl);
        var down = Source("Fora do ar", "http://127.0.0.1:9");

        static ApiOperation Op(ApiSource api, string name, string path, params (string Name, ParameterLocation In)[] parameters) => new()
        {
            Id = Guid.NewGuid(), ApiSource = api, OperationKey = name, Method = "GET", PathTemplate = path, ImportedName = name,
            InputSchemaJson = """{"type":"object"}""",
            BindingsJson = BindingsSerializer.Serialize([.. parameters.Select(p => new ParameterBinding(p.Name, p.In, p.In == ParameterLocation.Path))]),
            Enabled = true
        };

        ApiOperation[] operations =
        [
            Op(crm, "get_contact", "/api/contacts/{email}", ("email", ParameterLocation.Path), ("q", ParameterLocation.Query)),
            Op(crm, "get_person", "/api/people/{name}", ("name", ParameterLocation.Path), ("q", ParameterLocation.Query)),
            Op(crm, "get_status", "/api/status/{code}", ("code", ParameterLocation.Path)),
            Op(crm, "get_slow", "/api/slow", ("q", ParameterLocation.Query)),
            Op(crm, "get_header", "/api/header", ("X-Note", ParameterLocation.Header)),
            Op(crm, "get_nul", "/api/nul"),
            Op(down, "get_unreachable", "/api/people/{name}", ("name", ParameterLocation.Path), ("q", ParameterLocation.Query))
        ];

        var token = TokenHasher.NewToken();
        db.ApiOperations.AddRange(operations);
        db.McpServers.Add(new McpServer
        {
            Id = Guid.NewGuid(), Slug = "crm", Name = "CRM", TokenHash = TokenHasher.Hash(token), Enabled = true, CreatedAt = DateTime.UtcNow,
            Operations = [.. operations.Select(o => new McpServerOperation { ApiOperationId = o.Id })]
        });
        await db.SaveChangesAsync();
        return token;
    }
}

/// <summary>
/// App com a telemetria ligada, um só para a classe: com dois <c>TracerProvider</c> vivos no processo, o amostrador do
/// Azure Monitor falha ao iniciar uma atividade (tag <c>microsoft.sample_rate</c> repetida).
/// </summary>
public sealed class TelemetryAppFactory : AppFactory
{
    // Connection string válida no formato, apontando para uma porta fechada: nada sai da máquina.
    private const string FakeConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://127.0.0.1:9/;LiveEndpoint=http://127.0.0.1:9/";

    public ConcurrentQueue<Activity> Captured { get; } = new();
    public ConcurrentQueue<string> Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", FakeConnectionString);
        // Processadores de teste registrados depois dos da API: veem o que segue para a exportação.
        builder.ConfigureTestServices(s => s
            .ConfigureOpenTelemetryTracerProvider(t => t.AddProcessor(new Capture(Captured)))
            .ConfigureOpenTelemetryLoggerProvider(l => l.AddProcessor(new CaptureLogs(Logs))));
    }

    private sealed class Capture(ConcurrentQueue<Activity> captured) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data) => captured.Enqueue(data);
    }

    // O LogRecord é reaproveitado depois do OnEnd: guarda o texto na hora.
    private sealed class CaptureLogs(ConcurrentQueue<string> captured) : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data) => captured.Enqueue(string.Join('\n',
            [data.CategoryName, data.FormattedMessage, data.Body, data.Exception?.ToString(),
             .. (data.Attributes ?? []).Select(a => a.Value?.ToString())]));
    }
}
