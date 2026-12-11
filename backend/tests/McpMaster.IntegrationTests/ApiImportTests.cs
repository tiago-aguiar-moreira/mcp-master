using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using McpMaster.IntegrationTests.Fixtures;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class ApiImportTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private static string Spec(params string[] operationIds) =>
        """{"openapi":"3.0.0","info":{"title":"t","version":"1"},"paths":{""" +
        string.Join(",", operationIds.Select((id, i) =>
            "\"/p" + i + "\":{\"get\":{\"operationId\":\"" + id + "\",\"responses\":{\"200\":{\"description\":\"ok\"}}}}")) +
        "}}";

    private async Task<(HttpClient Client, Guid ApiId)> NewApiAsync()
    {
        await factory.ResetDatabaseAsync();
        var client = factory.CreateClient();
        var created = await client.PostAsJsonAsync("/api/apis", new { name = "A", baseUrl = "https://example.com" });
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        return (client, body.GetProperty("id").GetGuid());
    }

    private static async Task<List<Op>> OpsAsync(HttpClient c, Guid apiId) =>
        (await c.GetFromJsonAsync<List<Op>>($"/api/apis/{apiId}/operations"))!;

    [Fact]
    public async Task Import_NewOperations_StartDisabled()
    {
        var (client, apiId) = await NewApiAsync();
        var json = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Specs", "cutout-v1.json"));

        var response = await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = json });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        summary.GetProperty("added").GetInt32().ShouldBeGreaterThan(0);
        var ops = await OpsAsync(client, apiId);
        ops.Count.ShouldBe(summary.GetProperty("added").GetInt32());
        ops.ShouldAllBe(o => !o.Enabled && !o.RemovedFromSpec);
    }

    [Fact]
    public async Task Reimport_PreservesCustomizationAndEnabled()
    {
        var (client, apiId) = await NewApiAsync();
        await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("opA", "opB") });
        var opA = (await OpsAsync(client, apiId)).Single(o => o.OperationKey == "opA");
        (await client.PatchAsJsonAsync($"/api/operations/{opA.Id}",
            new { enabled = true, customName = "meu_a", customDescription = "minha desc" })).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("opA", "opB") });

        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        summary.GetProperty("added").GetInt32().ShouldBe(0);
        summary.GetProperty("removed").GetInt32().ShouldBe(0);
        var after = (await OpsAsync(client, apiId)).Single(o => o.OperationKey == "opA");
        after.Enabled.ShouldBeTrue();
        after.CustomName.ShouldBe("meu_a");
        after.CustomDescription.ShouldBe("minha desc");
        after.ToolName.ShouldBe("meu_a");
    }

    [Fact]
    public async Task Reimport_RenamedOperationId_MarksOldRemovedAndDisabled_NewDisabled()
    {
        var (client, apiId) = await NewApiAsync();
        await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("oldOp") });
        var old = (await OpsAsync(client, apiId)).Single();
        (await client.PatchAsJsonAsync($"/api/operations/{old.Id}", new { enabled = true })).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("newOp") });

        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        summary.GetProperty("added").GetInt32().ShouldBe(1);
        summary.GetProperty("removed").GetInt32().ShouldBe(1);
        var ops = await OpsAsync(client, apiId);
        ops.Count.ShouldBe(2);
        var oldAfter = ops.Single(o => o.OperationKey == "oldOp");
        oldAfter.RemovedFromSpec.ShouldBeTrue();
        oldAfter.Enabled.ShouldBeFalse();
        var created = ops.Single(o => o.OperationKey == "newOp");
        created.Enabled.ShouldBeFalse();
        created.RemovedFromSpec.ShouldBeFalse();
    }

    [Fact]
    public async Task Import_InvalidJson_Returns422()
    {
        var (client, apiId) = await NewApiAsync();

        var response = await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = "{ não é json" });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("error").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Import_DuplicateOperationId_Returns422()
    {
        var (client, apiId) = await NewApiAsync();

        var response = await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("dup", "dup") });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("error").GetString()!.ShouldContain("operationId repetido na spec");
    }

    [Fact]
    public async Task Import_InvalidOperationIdName_FallsBackToMethodAndPath()
    {
        var (client, apiId) = await NewApiAsync();

        (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = Spec("!!!") })).EnsureSuccessStatusCode();

        var op = (await OpsAsync(client, apiId)).Single();
        op.ImportedName.ShouldBe("get_p0");
    }

    private static string SpecWithMethod(string method, string operationId) =>
        """{"openapi":"3.0.0","info":{"title":"t","version":"1"},"paths":{"/p":{""" +
        "\"" + method + "\":{\"operationId\":\"" + operationId + "\",\"responses\":{\"200\":{\"description\":\"ok\"}}}}}}";

    [Theory]
    [InlineData("delete", true)]
    [InlineData("get", false)]
    [InlineData("post", false)]
    [InlineData("put", false)]
    [InlineData("patch", false)]
    public async Task Import_NewOperation_RequiresApprovalOnlyForDelete(string method, bool expected)
    {
        var (client, apiId) = await NewApiAsync();

        (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod(method, "op") })).EnsureSuccessStatusCode();

        (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBe(expected);
    }

    [Fact]
    public async Task Reimport_MethodChangedToDelete_RequiresApproval()
    {
        var (client, apiId) = await NewApiAsync();
        await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod("get", "op") });

        (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = SpecWithMethod("delete", "op") })).EnsureSuccessStatusCode();

        (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBeTrue();
    }

    [Fact]
    public async Task PatchRequiresApproval_SurvivesOtherPatchesAndReimport()
    {
        var (client, apiId) = await NewApiAsync();
        var spec = SpecWithMethod("delete", "op");
        await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = spec });
        var id = (await OpsAsync(client, apiId)).Single().Id;

        // Patch sem o campo mantém o valor.
        (await client.PatchAsJsonAsync($"/api/operations/{id}", new { enabled = true })).EnsureSuccessStatusCode();
        (await OpsAsync(client, apiId)).Single().RequiresApproval.ShouldBeTrue();

        (await client.PatchAsJsonAsync($"/api/operations/{id}", new { requiresApproval = false })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/apis/{apiId}/import", new { specJson = spec })).EnsureSuccessStatusCode();

        var after = (await OpsAsync(client, apiId)).Single();
        after.RequiresApproval.ShouldBeFalse();
        after.Enabled.ShouldBeTrue();
    }

    private sealed record Op(Guid Id, string OperationKey, string ToolName, string ImportedName, string? CustomName,
        string? CustomDescription, bool Enabled, bool RemovedFromSpec, bool RequiresApproval);
}
