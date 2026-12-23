using System.Text.Json;
using McpMaster.Api.Apis;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Logs;
using McpMaster.Api.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Mcp;

/// <summary>Os logs da aplicação são exportados: a mensagem de uma exceção pode citar argumento ou resposta.</summary>
public class ToolExecutorLoggingTests
{
    private const string Sensitive = "Anazq";

    private sealed class Capture : ILogger<ToolExecutor>
    {
        public List<(string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((formatter(state, exception), exception));
    }

    private sealed class Factory(Exception error) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(error));

        private sealed class Handler(Exception error) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
                throw error;
        }
    }

    private sealed class Writer(Exception? error) : IToolCallLogWriter
    {
        public Task WriteAsync(ToolCallLog entry, CancellationToken ct) => error is null ? Task.CompletedTask : throw error;
    }

    private sealed class Protector : ICredentialProtector
    {
        public string Protect(string plaintext) => plaintext;
        public string Unprotect(string protectedValue) => protectedValue;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failures_are_logged_without_exception_or_its_message(bool failInWriter)
    {
        var error = new InvalidOperationException($"valor inválido: {Sensitive}");
        var logger = new Capture();
        var executor = new ToolExecutor(
            new Factory(failInWriter ? new HttpRequestException("sem rede") : error),
            new Protector(), new Writer(failInWriter ? error : null), Options.Create(new McpOptions()), logger);
        var op = new ApiOperation
        {
            Method = "GET",
            PathTemplate = "/items",
            ImportedName = "get_items",
            BindingsJson = "[]",
            ApiSource = new ApiSource { BaseUrl = "https://downstream.test", TimeoutSeconds = 5 }
        };

        await executor.ExecuteAsync(new McpServer { Slug = "s" }, op, new Dictionary<string, JsonElement>(), default);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Exception.ShouldBeNull();
        entry.Message.ShouldContain(nameof(InvalidOperationException));
        entry.Message.ShouldNotContain(Sensitive);
    }
}
