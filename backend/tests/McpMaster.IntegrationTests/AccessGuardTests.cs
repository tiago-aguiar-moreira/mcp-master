using System.Net;
using System.Text;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Servers;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class AccessGuardTests : IClassFixture<AppFactory>
{
    private const string OwnerId = "11111111-2222-3333-4444-555555555555";
    private const string PrincipalHeader = "X-MS-CLIENT-PRINCIPAL-ID";

    private readonly AppFactory _factory;
    private readonly WebApplicationFactory<Program> _app;

    public AccessGuardTests(AppFactory factory)
    {
        _factory = factory;
        _app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:Enabled", "true");
            b.UseSetting("Auth:OwnerObjectId", OwnerId);
        });
    }

    private HttpClient NoRedirectClient() =>
        _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Health_IsPublic()
    {
        var response = await NoRedirectClient().GetAsync("/api/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Mcp_BypassesGuard_ButNeedsToken()
    {
        await _factory.ResetDatabaseAsync();
        var token = TokenHasher.NewToken();
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.McpServers.Add(new McpServer
            {
                Id = Guid.NewGuid(),
                Slug = "guarded",
                Name = "Guarded",
                TokenHash = TokenHasher.Hash(token),
                Enabled = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var http = NoRedirectClient();
        Task<HttpResponseMessage> Initialize(string? bearer)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/mcp/guarded")
            {
                Content = new StringContent(
                    """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
                    Encoding.UTF8, "application/json")
            };
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (bearer is not null) request.Headers.Authorization = new("Bearer", bearer);
            return http.SendAsync(request);
        }

        (await Initialize(null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Initialize(token)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Api_WithoutPrincipal_Returns401()
    {
        var response = await NoRedirectClient().GetAsync("/api/servers");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Não autenticado");
    }

    [Fact]
    public async Task Api_WithOwnerPrincipal_Passes()
    {
        var http = NoRedirectClient();
        http.DefaultRequestHeaders.Add(PrincipalHeader, OwnerId.ToUpperInvariant());

        var response = await http.GetAsync("/api/servers");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Api_WithOtherPrincipal_Returns401()
    {
        var http = NoRedirectClient();
        http.DefaultRequestHeaders.Add(PrincipalHeader, Guid.NewGuid().ToString());

        var response = await http.GetAsync("/api/servers");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Spa_WithoutSession_RedirectsToLogin()
    {
        var response = await NoRedirectClient().GetAsync("/servers?tab=1");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString
            .ShouldBe("/.auth/login/aad?post_login_redirect_uri=%2Fservers%3Ftab%3D1");
    }

    [Fact]
    public async Task Spa_DoubleSlashPath_RedirectTargetStaysLocal()
    {
        var response = await NoRedirectClient().GetAsync("http://localhost//evil.com/x");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var location = response.Headers.Location!.OriginalString;
        location.ShouldContain("post_login_redirect_uri=%2Fevil.com%2Fx");
        location.ShouldNotContain("%2F%2F");
    }

    [Fact]
    public async Task ApiHealthExtra_IsGuarded()
    {
        var response = await NoRedirectClient().GetAsync("/api/health/extra");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task McpPrefixLookalike_IsGuarded()
    {
        var response = await NoRedirectClient().GetAsync("/mcpx");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }
}
