using McpMaster.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit;

namespace McpMaster.IntegrationTests;

// No Azure o Easy Auth deixa passar anônimo: em Production, subir sem o guard configurado deixaria a API aberta.
public class AuthStartupTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private Exception? StartWith(string enabled, string ownerId) =>
        Record.Exception(() => factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Auth:Enabled", enabled);
            b.UseSetting("Auth:OwnerObjectId", ownerId);
        }).CreateClient());

    [Theory]
    [InlineData("false", "owner")]
    [InlineData("true", "")]
    public void Production_WithoutCompleteAuth_RefusesToStart(string enabled, string ownerId)
    {
        var error = StartWith(enabled, ownerId).ShouldNotBeNull();
        error.ToString().ShouldContain("Auth incompleto em Production");
    }

    [Fact]
    public void Production_WithCompleteAuth_Starts()
    {
        StartWith("true", "owner").ShouldBeNull();
    }
}
