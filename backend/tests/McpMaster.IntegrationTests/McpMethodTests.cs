using System.Net;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

/// <summary>
/// O transporte Streamable HTTP exige stream SSE ou 405 para GET. Como o endpoint é stateless (não há stream), um GET
/// que caísse no SPA devolveria 200 com HTML e o cliente reconectaria em loop.
/// </summary>
public sealed class McpMethodTests : IClassFixture<AppFactory>, IDisposable
{
    private const string SpaHtml = "<!doctype html><title>painel</title>";

    // wwwroot de mentira: o do repositório é gerado pelo build do front e pode não existir.
    private readonly string _webRoot = Directory.CreateTempSubdirectory("mcpmaster-wwwroot-").FullName;
    private readonly WebApplicationFactory<Program> _app;

    public McpMethodTests(AppFactory factory)
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), SpaHtml);
        _app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.Configure<StaticFileOptions>(o => o.FileProvider = new PhysicalFileProvider(_webRoot))));
    }

    public void Dispose()
    {
        _app.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Theory]
    [InlineData("GET", "/mcp/qualquer")]
    [InlineData("HEAD", "/mcp/qualquer")]
    [InlineData("DELETE", "/mcp/qualquer")]
    [InlineData("GET", "/mcp/qualquer/sse")]
    [InlineData("GET", "/mcp/qualquer/.well-known/oauth-protected-resource")]
    [InlineData("GET", "/mcp/qualquer/arquivo.js")]
    [InlineData("GET", "/mcp")]
    [InlineData("GET", "/MCP/qualquer")]
    public async Task Mcp_paths_answer_405_instead_of_the_spa(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Accept.ParseAdd("text/event-stream");

        var response = await _app.CreateClient().SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.ShouldBe(["POST"]);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/servers")]
    [InlineData("/mcpx")]
    public async Task Spa_routes_still_serve_the_index(string path)
    {
        var response = await _app.CreateClient().GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe(SpaHtml);
    }
}
