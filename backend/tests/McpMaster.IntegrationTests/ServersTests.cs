using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using McpMaster.Api.Data;
using McpMaster.Api.Data.Entities;
using McpMaster.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class ServersTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private async Task<(HttpClient Client, Guid ServerId)> CreateServerAsync(string slug = "meu-server")
    {
        await factory.ResetDatabaseAsync();
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/servers", new { slug, name = "Meu servidor" });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (client, json.GetProperty("id").GetGuid());
    }

    private async Task<Guid[]> SeedOperationsAsync(params string[] importedNames)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var api = new ApiSource { Id = Guid.NewGuid(), Name = "Api", BaseUrl = "https://example.com", CreatedAt = DateTime.UtcNow };
        var ops = importedNames.Select((n, i) => new ApiOperation
        {
            Id = Guid.NewGuid(), ApiSource = api, OperationKey = $"op{i}", Method = "GET",
            PathTemplate = $"/p{i}", ImportedName = n, Enabled = true
        }).ToList();
        db.ApiSources.Add(api);
        db.ApiOperations.AddRange(ops);
        await db.SaveChangesAsync();
        return ops.Select(o => o.Id).ToArray();
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Maiusculo")]
    [InlineData("-comeca-com-hifen")]
    [InlineData("com espaco")]
    [InlineData("ab\n")]
    public async Task Create_InvalidSlug_Returns400(string slug)
    {
        await factory.ResetDatabaseAsync();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/servers", new { slug, name = "X" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_DuplicateSlug_Returns409()
    {
        var (client, _) = await CreateServerAsync("dup");

        var response = await client.PostAsJsonAsync("/api/servers", new { slug = "dup", name = "Outro" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_CannotChangeSlug()
    {
        var (client, id) = await CreateServerAsync("original");

        var put = await client.PutAsJsonAsync($"/api/servers/{id}",
            new { slug = "novo-slug", name = "Renomeado", enabled = false });

        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        var got = await client.GetFromJsonAsync<JsonElement>($"/api/servers/{id}");
        got.GetProperty("slug").GetString().ShouldBe("original");
        got.GetProperty("name").GetString().ShouldBe("Renomeado");
        got.GetProperty("enabled").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task LinkOperations_DuplicateToolNames_Returns409()
    {
        var (client, id) = await CreateServerAsync();
        var ops = await SeedOperationsAsync("listar", "listar", "outra");

        var response = await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = ops });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Nomes de ferramenta repetidos neste servidor: listar");

        var ok = await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = new[] { ops[0], ops[2] } });
        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        var got = await client.GetFromJsonAsync<JsonElement>($"/api/servers/{id}");
        got.GetProperty("operationIds").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task RenameOperation_CollidingInSharedServer_Returns409()
    {
        var (client, id) = await CreateServerAsync();
        var ops = await SeedOperationsAsync("alfa", "beta", "gama");
        (await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = new[] { ops[0], ops[1] } }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var collide = await client.PatchAsJsonAsync($"/api/operations/{ops[0]}", new { customName = "beta" });
        var free = await client.PatchAsJsonAsync($"/api/operations/{ops[0]}", new { customName = "novo" });
        var unlinked = await client.PatchAsJsonAsync($"/api/operations/{ops[2]}", new { customName = "beta" });

        collide.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        free.StatusCode.ShouldBe(HttpStatusCode.OK);
        unlinked.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LinkOperations_ReplaceOverlappingSet_Works()
    {
        var (client, id) = await CreateServerAsync();
        var ops = await SeedOperationsAsync("a", "b", "c");
        (await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = new[] { ops[0], ops[1] } }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var second = await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = new[] { ops[0], ops[2] } });

        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var got = await client.GetFromJsonAsync<JsonElement>($"/api/servers/{id}");
        got.GetProperty("operationIds").EnumerateArray().Select(e => e.GetGuid()).ShouldBe([ops[0], ops[2]], ignoreOrder: true);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.McpServerOperations.AnyAsync(l => l.ApiOperationId == ops[1])).ShouldBeFalse();
    }

    [Fact]
    public async Task ClearCustomName_CollidingImportedNameInSharedServer_Returns409()
    {
        var (client, id) = await CreateServerAsync();
        var ops = await SeedOperationsAsync("alfa", "beta");
        (await client.PatchAsJsonAsync($"/api/operations/{ops[0]}", new { customName = "renomeada" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = ops })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PatchAsJsonAsync($"/api/operations/{ops[1]}", new { customName = "alfa" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var clear = await client.PatchAsJsonAsync($"/api/operations/{ops[0]}", new { customName = "" });

        clear.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GenerateToken_ReturnsTokenOnce_AndOldStopsWorking()
    {
        var (client, id) = await CreateServerAsync("tok");
        (await client.GetFromJsonAsync<JsonElement>($"/api/servers/{id}")).GetProperty("hasToken").GetBoolean().ShouldBeFalse();

        var first = (await (await client.PostAsync($"/api/servers/{id}/token", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        var second = (await (await client.PostAsync($"/api/servers/{id}/token", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;

        second.ShouldNotBe(first);
        (await PostMcpAsync(client, "tok", first)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await PostMcpAsync(client, "tok", second)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await client.GetStringAsync($"/api/servers/{id}");
        body.ShouldNotContain(second);
        body.ShouldNotContain("tokenHash");
        (await client.GetStringAsync("/api/servers")).ShouldNotContain(second);
        body.ShouldContain("\"hasToken\":true");
    }

    private static async Task<HttpResponseMessage> PostMcpAsync(HttpClient client, string slug, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/mcp/{slug}")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""", Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new("Bearer", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task List_Get_Delete_Work()
    {
        var (client, id) = await CreateServerAsync("lista");
        var ops = await SeedOperationsAsync("a");
        await client.PutAsJsonAsync($"/api/servers/{id}/operations", new { operationIds = ops });

        var list = await client.GetFromJsonAsync<JsonElement>("/api/servers");
        list[0].GetProperty("toolCount").GetInt32().ShouldBe(1);

        (await client.DeleteAsync($"/api/servers/{id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/servers/{id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
