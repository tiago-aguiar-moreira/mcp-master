using System.Net;
using System.Text;
using System.Text.Json;
using McpMaster.Api.Apis;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Logs;
using McpMaster.Api.Mcp;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Mcp;

public class ToolExecutorTests
{
    private const string Secret = "s3cr3t-token";

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Last = request;
            return respond(request, ct);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private sealed class FakeProtector : ICredentialProtector
    {
        public string Protect(string plaintext) => "P:" + plaintext;
        public string Unprotect(string protectedValue) => protectedValue["P:".Length..];
    }

    private sealed class CapturingWriter : IToolCallLogWriter
    {
        public List<ToolCallLog> Entries { get; } = [];

        public Task WriteAsync(ToolCallLog entry, CancellationToken ct)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingWriter : IToolCallLogWriter
    {
        public Task WriteAsync(ToolCallLog entry, CancellationToken ct) => throw new InvalidOperationException("db down");
    }

    private static Dictionary<string, JsonElement> Args(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static (ToolExecutor Executor, FakeHandler Handler) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
        IToolCallLogWriter writer,
        McpOptions? options = null)
    {
        var handler = new FakeHandler(respond);
        return (new ToolExecutor(new FakeFactory(handler), new FakeProtector(), writer, Options.Create(options ?? new McpOptions())), handler);
    }

    private static ApiOperation Op(
        string method = "GET",
        string path = "/items/{id}",
        IReadOnlyList<ParameterBinding>? bindings = null,
        string? headerName = null,
        string? protectedValue = null,
        int timeout = 30) => new()
    {
        Method = method,
        PathTemplate = path,
        ImportedName = "getItem",
        BindingsJson = BindingsSerializer.Serialize(bindings ?? [new ParameterBinding("id", ParameterLocation.Path, true)]),
        ApiSource = new ApiSource
        {
            BaseUrl = "https://api.test",
            CredentialHeaderName = headerName,
            CredentialValueProtected = protectedValue,
            TimeoutSeconds = timeout
        }
    };

    private static McpServer Server() => new() { Id = Guid.NewGuid(), Slug = "demo" };

    private static string Text(CallToolResult result) => ((TextContentBlock)result.Content.Single()).Text;

    [Fact]
    public async Task Execute_Success_ReturnsJsonText_AndLogs()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) => Task.FromResult(Json("""{"ok":true}""")), writer);
        var server = Server();

        var result = await executor.ExecuteAsync(server, Op(), Args("""{"id":"7"}"""), CancellationToken.None);

        result.IsError.ShouldNotBe(true);
        Text(result).ShouldBe("""{"ok":true}""");
        var log = writer.Entries.Single();
        log.McpServerId.ShouldBe(server.Id);
        log.ServerSlug.ShouldBe("demo");
        log.ToolName.ShouldBe("getItem");
        log.HttpMethod.ShouldBe("GET");
        log.Url.ShouldBe("https://api.test/items/7");
        log.StatusCode.ShouldBe(200);
        log.IsError.ShouldBeFalse();
        log.ResponseExcerpt.ShouldBe("""{"ok":true}""");
        log.ArgumentsJson.ShouldContain("\"id\"");
    }

    [Fact]
    public async Task Execute_InjectsCredentialHeader_AndLogDoesNotContainIt()
    {
        var writer = new CapturingWriter();
        var (executor, handler) = Create((_, _) => Task.FromResult(Json("{}")), writer);
        var op = Op(headerName: "X-Api-Key", protectedValue: new FakeProtector().Protect(Secret));

        await executor.ExecuteAsync(Server(), op, Args("""{"id":"7"}"""), CancellationToken.None);

        handler.Last!.Headers.GetValues("X-Api-Key").Single().ShouldBe(Secret);
        var log = writer.Entries.Single();
        JsonSerializer.Serialize(log).ShouldNotContain(Secret);
    }

    [Fact]
    public async Task Execute_SpecHeaderWithCredentialName_IsDropped_CredentialIsOnlyValue()
    {
        var writer = new CapturingWriter();
        var (executor, handler) = Create((_, _) => Task.FromResult(Json("{}")), writer);
        var op = Op(
            bindings: [new ParameterBinding("id", ParameterLocation.Path, true), new ParameterBinding("x-api-key", ParameterLocation.Header, false)],
            headerName: "X-Api-Key", protectedValue: new FakeProtector().Protect(Secret));

        await executor.ExecuteAsync(Server(), op, Args("""{"id":"7","x-api-key":"llm-chosen"}"""), CancellationToken.None);

        handler.Last!.Headers.GetValues("X-Api-Key").ShouldBe([Secret]);
    }

    [Fact]
    public async Task Execute_400_ReturnsIsErrorWithBody()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) => Task.FromResult(Json("""{"error":"id inválido"}""", HttpStatusCode.BadRequest)), writer);

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"x"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldBe("HTTP 400 Bad Request\n{\"error\":\"id inválido\"}");
        var log = writer.Entries.Single();
        log.StatusCode.ShouldBe(400);
        log.IsError.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_Redirect_IsNotFollowed_ReturnsIsError()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = new StringContent("") };
            response.Headers.Location = new Uri("https://evil.test/steal");
            return Task.FromResult(response);
        }, writer);

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldContain("HTTP 302 Found");
        Text(result).ShouldEndWith("\nRedirecionamento para https://evil.test/steal não seguido");
        writer.Entries.Single().IsError.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_Timeout_ReturnsIsError()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Json("{}");
        }, writer);

        var result = await executor.ExecuteAsync(Server(), Op(timeout: 1), Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldBe("Tempo limite de 1s excedido ao chamar GET /items/{id}");
        var log = writer.Entries.Single();
        log.IsError.ShouldBeTrue();
        log.StatusCode.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_NetworkFailure_ReturnsIsError()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) => throw new HttpRequestException("boom"), writer);

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldBe("Falha de rede ao chamar GET /items/{id}: boom");
    }

    [Fact]
    public async Task Execute_Binary_ReturnsDescription()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) =>
        {
            var content = new ByteArrayContent(new byte[1234]);
            content.Headers.ContentType = new("image/png");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }, writer);

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldNotBe(true);
        Text(result).ShouldBe("A operação devolveu conteúdo binário (image/png, 1234 bytes), que não é repassado.");
    }

    [Fact]
    public async Task Execute_LargeResponse_IsTruncatedWithNotice()
    {
        var writer = new CapturingWriter();
        var body = new string('a', 100);
        var (executor, _) = Create((_, _) => Task.FromResult(Json(body)),
            writer, new McpOptions { MaxResponseChars = 40, LogExcerptChars = 10 });

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        Text(result).ShouldBe(new string('a', 40) + "\n\n[resposta truncada: 40 de 100 caracteres]");
        writer.Entries.Single().ResponseExcerpt.ShouldBe(new string('a', 10));
    }

    [Fact]
    public async Task Execute_MissingRequiredArg_DoesNotCallHttp()
    {
        var writer = new CapturingWriter();
        var (executor, handler) = Create((_, _) => Task.FromResult(Json("{}")), writer);

        var result = await executor.ExecuteAsync(Server(), Op(), Args("{}"), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldBe("Parâmetro obrigatório ausente: id");
        handler.Calls.ShouldBe(0);
        writer.Entries.Single().StatusCode.ShouldBeNull();
    }

    private sealed class ThrowingProtector : ICredentialProtector
    {
        public string Protect(string plaintext) => plaintext;
        public string Unprotect(string protectedValue) => throw new System.Security.Cryptography.CryptographicException("key ring lost");
    }

    [Fact]
    public async Task Execute_UnprotectThrows_ReturnsIsErrorAndLogs()
    {
        var writer = new CapturingWriter();
        var handler = new FakeHandler((_, _) => Task.FromResult(Json("{}")));
        var executor = new ToolExecutor(new FakeFactory(handler), new ThrowingProtector(), writer, Options.Create(new McpOptions()));
        var op = Op(headerName: "X-Api-Key", protectedValue: "whatever");

        var result = await executor.ExecuteAsync(Server(), op, Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldBe("Não foi possível ler a credencial da API; cadastre-a novamente.");
        handler.Calls.ShouldBe(0);
        var log = writer.Entries.Single();
        log.IsError.ShouldBeTrue();
        log.StatusCode.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_InvalidBindingsJson_ReturnsIsErrorAndLogs()
    {
        var writer = new CapturingWriter();
        var (executor, handler) = Create((_, _) => Task.FromResult(Json("{}")), writer);
        var op = Op();
        op.BindingsJson = "not json";

        var result = await executor.ExecuteAsync(Server(), op, Args("""{"id":"1"}"""), CancellationToken.None);

        result.IsError.ShouldBe(true);
        Text(result).ShouldStartWith("Erro interno ao executar GET /items/{id}: ");
        handler.Calls.ShouldBe(0);
        writer.Entries.Single().IsError.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_Redirect_LocationLineSurvivesTruncation()
    {
        var writer = new CapturingWriter();
        var (executor, _) = Create((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = new StringContent(new string('x', 100)) };
            response.Headers.Location = new Uri("https://evil.test/steal");
            return Task.FromResult(response);
        }, writer, new McpOptions { MaxResponseChars = 20 });

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        Text(result).ShouldEndWith("\nRedirecionamento para https://evil.test/steal não seguido");
    }

    [Fact]
    public async Task Execute_LogWriterThrows_StillReturnsResult()
    {
        var (executor, _) = Create((_, _) => Task.FromResult(Json("""{"ok":true}""")), new ThrowingWriter());

        var result = await executor.ExecuteAsync(Server(), Op(), Args("""{"id":"1"}"""), CancellationToken.None);

        Text(result).ShouldBe("""{"ok":true}""");
    }
}
