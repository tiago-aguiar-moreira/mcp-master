using System.Net;
using System.Net.Http.Json;
using McpMaster.Api.Data;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class ApisTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private const string MiniSpec = """
        {"openapi":"3.0.0","info":{"title":"t","version":"1"},"paths":{"/a":{"get":{"operationId":"getA","responses":{"200":{"description":"ok"}}}}}}
        """;

    [Fact]
    public async Task Create_StoresCredentialProtected_AndNeverReturnsIt()
    {
        await factory.ResetDatabaseAsync();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/apis", new
        {
            name = "Cutout",
            baseUrl = "https://example.com",
            credentialHeaderName = "X-Api-Key",
            credentialValue = "secret"
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await response.Content.ReadAsStringAsync();
        created.ShouldNotContain("secret");
        created.ShouldContain("\"hasCredential\":true");

        var get = await client.GetStringAsync("/api/apis");
        get.ShouldNotContain("secret");
        get.ShouldContain("\"hasCredential\":true");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var api = await db.ApiSources.SingleAsync();
        api.CredentialValueProtected.ShouldNotBeNull();
        api.CredentialValueProtected.ShouldNotBe("secret");
    }

    [Fact]
    public async Task Create_InvalidBaseUrl_Returns400()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/apis", new { name = "x", baseUrl = "ftp://x" });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("X Api")]
    [InlineData("X:Api")]
    [InlineData("X-Api\u000d\u000aEvil")]
    public async Task Create_InvalidCredentialHeaderName_Returns400(string headerName)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/apis",
            new { name = "x", baseUrl = "https://x.test", credentialHeaderName = headerName });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Nome de header de credencial inválido.");
    }

    [Fact]
    public async Task PatchOperation_InvalidToolName_Returns400()
    {
        var (_, opId) = await SeedAsync();
        var client = factory.CreateClient();

        var response = await client.PatchAsJsonAsync($"/api/operations/{opId}", new { customName = "nome inválido!" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PatchOperation_EnableRemoved_Returns409()
    {
        var (apiId, opId) = await SeedAsync();
        var client = factory.CreateClient();
        var empty = """{"openapi":"3.0.0","info":{"title":"t","version":"1"},"paths":{}}""";
        (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = empty })).EnsureSuccessStatusCode();

        var response = await client.PatchAsJsonAsync($"/api/operations/{opId}", new { enabled = true });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task PatchOperation_SetsAndClearsCustomName()
    {
        var (_, opId) = await SeedAsync();
        var client = factory.CreateClient();

        (await client.PatchAsJsonAsync($"/api/operations/{opId}", new { customName = "meu_nome", enabled = true }))
            .EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var op = await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiOperations.SingleAsync();
            op.CustomName.ShouldBe("meu_nome");
            op.Enabled.ShouldBeTrue();
        }

        (await client.PatchAsJsonAsync($"/api/operations/{opId}", new { customName = "" })).EnsureSuccessStatusCode();
        using var scope2 = factory.Services.CreateScope();
        (await scope2.ServiceProvider.GetRequiredService<AppDbContext>().ApiOperations.SingleAsync()).CustomName.ShouldBeNull();
    }

    private async Task<(Guid ApiId, Guid OpId)> SeedAsync()
    {
        await factory.ResetDatabaseAsync();
        var client = factory.CreateClient();
        var created = await client.PostAsJsonAsync("/api/apis", new { name = "A", baseUrl = "https://example.com" });
        var api = await created.Content.ReadFromJsonAsync<IdBody>();
        (await client.PostAsJsonAsync($"/api/apis/{api!.Id}/import", new { specJson = MiniSpec })).EnsureSuccessStatusCode();
        var ops = await client.GetFromJsonAsync<List<IdBody>>($"/api/apis/{api.Id}/operations");
        return (api.Id, ops!.Single().Id);
    }

    private sealed record IdBody(Guid Id);
}
