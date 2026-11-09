using System.Text.Json;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Mcp;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Mcp;

public class ToolRequestBuilderTests
{
    private static Dictionary<string, JsonElement> Args(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void Build_SubstitutesAndEscapesPathParams()
    {
        var bindings = new[] { new ParameterBinding("id", ParameterLocation.Path, true) };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items/{id}", bindings, Args("""{"id":"a/b c#d"}"""));

        result.Error.ShouldBeNull();
        result.Request!.RequestUri!.OriginalString.ShouldBe("https://api.test/items/a%2Fb%20c%23d");
        result.Request.Method.ShouldBe(HttpMethod.Get);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void Build_DotSegmentPathValue_ReturnsError(string value)
    {
        var bindings = new[] { new ParameterBinding("id", ParameterLocation.Path, true) };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items/{id}", bindings, Args($$"""{"id":"{{value}}"}"""));

        result.Request.ShouldBeNull();
        result.Error.ShouldBe($"Valor inválido para o parâmetro de caminho id: {value}");
    }

    [Fact]
    public void Build_QueryArrayRepeats()
    {
        var bindings = new[] { new ParameterBinding("tag", ParameterLocation.Query, false) };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items", bindings, Args("""{"tag":["a","b"]}"""));

        result.Request!.RequestUri!.OriginalString.ShouldBe("https://api.test/items?tag=a&tag=b");
    }

    [Fact]
    public void Build_NumberArgument_IsRawText()
    {
        var bindings = new[] { new ParameterBinding("epNum", ParameterLocation.Query, false) };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/ep", bindings, Args("""{"epNum":71}"""));

        result.Request!.RequestUri!.OriginalString.ShouldBe("https://api.test/ep?epNum=71");
    }

    [Fact]
    public void Build_MissingRequired_ReturnsError()
    {
        var bindings = new[] { new ParameterBinding("id", ParameterLocation.Path, true) };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items/{id}", bindings, null);

        result.Request.ShouldBeNull();
        result.Error.ShouldBe("Parâmetro obrigatório ausente: id");
    }

    [Fact]
    public async Task Build_Body_IsSentAsJson()
    {
        var bindings = new[] { new ParameterBinding("body", ParameterLocation.Body, true) };

        var result = ToolRequestBuilder.Build("https://api.test", "POST", "/items", bindings, Args("""{"body":{"name":"x"}}"""));

        result.Request!.Content!.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await result.Request.Content.ReadAsStringAsync()).ShouldBe("""{"name":"x"}""");
    }

    [Fact]
    public void Build_TrailingSlashBaseUrl_NoDoubleSlash()
    {
        var result = ToolRequestBuilder.Build("https://api.test/", "GET", "/items", [], null);

        result.Request!.RequestUri!.OriginalString.ShouldBe("https://api.test/items");
    }

    [Fact]
    public void Build_Header_IsAdded_AndNullOptionalOmitted()
    {
        var bindings = new[]
        {
            new ParameterBinding("X-Flag", ParameterLocation.Header, false),
            new ParameterBinding("X-Other", ParameterLocation.Header, false),
        };

        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items", bindings, Args("""{"X-Flag":true,"X-Other":null}"""));

        result.Request!.Headers.GetValues("X-Flag").ShouldBe(["true"]);
        result.Request.Headers.Contains("X-Other").ShouldBeFalse();
    }

    [Fact]
    public void Build_UnboundPathPlaceholder_ReturnsError()
    {
        var result = ToolRequestBuilder.Build("https://api.test", "GET", "/items/{id}", [], null);

        result.Request.ShouldBeNull();
        result.Error.ShouldBe("Parâmetro de caminho sem valor: id");
    }
}
