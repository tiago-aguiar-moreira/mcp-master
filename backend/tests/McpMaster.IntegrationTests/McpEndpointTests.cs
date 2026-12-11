using System.Net;
using System.Text;
using System.Text.Json;
using McpMaster.Api.Apis;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Servers;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class McpEndpointTests : IClassFixture<AppFactory>
{
    private const string Slug = "cutout";
    private const string Secret = "s3cr3t-api-key";

    private readonly AppFactory _factory;
    private readonly FakeDownstream _downstream = new();
    private readonly WebApplicationFactory<Program> _app;

    public McpEndpointTests(AppFactory factory)
    {
        _factory = factory;
        _app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient("downstream").ConfigurePrimaryHttpMessageHandler(() => _downstream)));
    }

    /// <summary>Handler falso da API downstream: registra cada requisição recebida.</summary>
    private sealed class FakeDownstream : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string? ApiKey)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;
            lock (Requests) Requests.Add((request.Method, request.RequestUri, key));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ok":true}""", Encoding.UTF8, "application/json")
            });
        }

        // O IHttpClientFactory descarta handlers expirados; o fake segue utilizável.
        protected override void Dispose(bool disposing) { }
    }

    private async Task<string> SeedAsync(bool serverEnabled = true, bool requiresApproval = false)
    {
        await _factory.ResetDatabaseAsync();
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<ICredentialProtector>();

        var api = new ApiSource
        {
            Id = Guid.NewGuid(),
            Name = "Cutout",
            BaseUrl = "https://downstream.test/v1",
            CredentialHeaderName = "X-Api-Key",
            CredentialValueProtected = protector.Protect(Secret),
            CreatedAt = DateTime.UtcNow
        };
        ApiOperation Op(string key, string name, bool enabled = true, bool removed = false, string? unsupported = null) => new()
        {
            Id = Guid.NewGuid(),
            ApiSource = api,
            OperationKey = key,
            Method = "GET",
            PathTemplate = "/items/{id}",
            ImportedName = name,
            ImportedDescription = $"Descrição de {name}",
            InputSchemaJson = """{"type":"object","properties":{"id":{"type":"string"},"x-api-key":{"type":"string"}},"required":["id","x-api-key"]}""",
            BindingsJson = BindingsSerializer.Serialize([new ParameterBinding("id", ParameterLocation.Path, true), new ParameterBinding("x-api-key", ParameterLocation.Header, true)]),
            Enabled = enabled,
            RemovedFromSpec = removed,
            UnsupportedReason = unsupported
        };

        var active = Op("GET /items/{id}#a", "get_item");
        active.RequiresApproval = requiresApproval;
        var disabled = Op("GET /items/{id}#b", "get_item_disabled", enabled: false);
        var removed = Op("GET /items/{id}#c", "get_item_removed", removed: true);
        var unsupported = Op("GET /items/{id}#d", "get_item_unsupported", unsupported: "multipart");
        var unlinked = Op("GET /items/{id}#e", "get_item_unlinked");

        var token = TokenHasher.NewToken();
        var server = new McpServer
        {
            Id = Guid.NewGuid(),
            Slug = Slug,
            Name = "Cutout MCP",
            Instructions = "Use as ferramentas do Cutout.",
            TokenHash = TokenHasher.Hash(token),
            Enabled = serverEnabled,
            CreatedAt = DateTime.UtcNow,
            Operations = [.. new[] { active, disabled, removed, unsupported }
                .Select(o => new McpServerOperation { ApiOperationId = o.Id })]
        };

        db.ApiSources.Add(api);
        db.ApiOperations.AddRange(active, disabled, removed, unsupported, unlinked);
        db.McpServers.Add(server);
        await db.SaveChangesAsync();
        return token;
    }

    private async Task<McpClient> ConnectAsync(string token)
    {
        var http = _app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, $"/mcp/{Slug}"),
                TransportMode = HttpTransportMode.StreamableHttp
            },
            http,
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private async Task<HttpResponseMessage> PostRawAsync(string slug, string? token)
    {
        var http = _app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/mcp/{slug}")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        return await http.SendAsync(request);
    }

    [Fact]
    public async Task ListTools_ReturnsOnlyEnabledLinkedOperations()
    {
        var token = await SeedAsync();
        await using var client = await ConnectAsync(token);

        var tools = await client.ListToolsAsync();

        var tool = tools.ShouldHaveSingleItem();
        tool.Name.ShouldBe("get_item");
        tool.Description.ShouldBe("Descrição de get_item");
        tool.ProtocolTool.InputSchema.GetProperty("required")[0].GetString().ShouldBe("id");
        var schema = tool.ProtocolTool.InputSchema;
        schema.GetProperty("properties").TryGetProperty("x-api-key", out _).ShouldBeFalse();
        schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ShouldBe(["id"]);
        client.ServerInstructions.ShouldBe("Use as ferramentas do Cutout.");
    }

    [Fact]
    public async Task ListTools_RequiresApproval_MarksToolForClientConfirmation()
    {
        var token = await SeedAsync(requiresApproval: true);
        await using var client = await ConnectAsync(token);

        var tool = (await client.ListToolsAsync()).ShouldHaveSingleItem().ProtocolTool;

        tool.Meta!["anthropic/requiresUserInteraction"]!.GetValueKind().ShouldBe(JsonValueKind.True);
        tool.Annotations!.DestructiveHint.ShouldBe(true);
        tool.Annotations.ReadOnlyHint.ShouldBe(false);
    }

    [Fact]
    public async Task ListTools_WithoutApproval_HasNoMetaNorAnnotations()
    {
        var token = await SeedAsync();
        await using var client = await ConnectAsync(token);

        var tool = (await client.ListToolsAsync()).ShouldHaveSingleItem().ProtocolTool;

        tool.Meta?.ContainsKey("anthropic/requiresUserInteraction").ShouldNotBe(true);
        tool.Annotations.ShouldBeNull();
    }

    [Fact]
    public async Task CallTool_ForwardsToDownstream_AndReturnsText()
    {
        var token = await SeedAsync();
        await using var client = await ConnectAsync(token);

        var result = await client.CallToolAsync("get_item", new Dictionary<string, object?> { ["id"] = "42" });

        (result.IsError ?? false).ShouldBeFalse();
        result.Content.OfType<TextContentBlock>().Single().Text.ShouldBe("""{"ok":true}""");

        var request = _downstream.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri!.ToString().ShouldBe("https://downstream.test/v1/items/42");
        request.ApiKey.ShouldBe(Secret);

        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = await db.ToolCallLogs.SingleAsync();
        log.ServerSlug.ShouldBe(Slug);
        log.ToolName.ShouldBe("get_item");
        log.HttpMethod.ShouldBe("GET");
        log.Url.ShouldBe("https://downstream.test/v1/items/42");
        log.StatusCode.ShouldBe(200);
        log.IsError.ShouldBeFalse();
    }

    [Fact]
    public async Task CallTool_DisabledTool_ReturnsIsErrorWithoutHttp()
    {
        var token = await SeedAsync();
        await using var client = await ConnectAsync(token);

        foreach (var name in new[] { "get_item_disabled", "get_item_removed", "get_item_unsupported", "get_item_unlinked" })
        {
            var result = await client.CallToolAsync(name, new Dictionary<string, object?> { ["id"] = "42" });

            result.IsError.ShouldBe(true);
            result.Content.OfType<TextContentBlock>().Single().Text.ShouldBe($"Ferramenta não encontrada: {name}");
        }

        _downstream.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_WithoutToken_Returns401()
    {
        await SeedAsync();

        var response = await PostRawAsync(Slug, token: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_WrongToken_Returns401()
    {
        await SeedAsync();

        var response = await PostRawAsync(Slug, TokenHasher.NewToken());

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_UnknownSlug_Returns404()
    {
        var token = await SeedAsync();

        var response = await PostRawAsync("nao-existe", token);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_DisabledServer_Returns404()
    {
        var token = await SeedAsync(serverEnabled: false);

        var response = await PostRawAsync(Slug, token);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }
}
