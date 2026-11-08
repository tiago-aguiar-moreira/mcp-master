using System.Net;
using System.Net.Http.Json;
using McpMaster.IntegrationTests.Fixtures;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

public class HealthTests(AppFactory factory) : IClassFixture<AppFactory>
{
    [Fact]
    public async Task Health_ReturnsOk()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<HealthBody>();
        body!.Ok.ShouldBeTrue();
    }

    private sealed record HealthBody(bool Ok);
}
