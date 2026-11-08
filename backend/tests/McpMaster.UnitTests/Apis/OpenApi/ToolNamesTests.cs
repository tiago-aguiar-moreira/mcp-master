using Xunit;
using McpMaster.Api.Apis.OpenApi;
using Shouldly;

namespace McpMaster.UnitTests.Apis.OpenApi;

public class ToolNamesTests
{
    [Fact]
    public void Sanitize_KeepsValidName() => ToolNames.Sanitize("listShorts").ShouldBe("listShorts");

    [Fact]
    public void Sanitize_ReplacesInvalidChars() => ToolNames.Sanitize("get /api/x").ShouldBe("get_api_x");

    [Fact]
    public void Sanitize_TruncatesTo64()
    {
        var result = ToolNames.Sanitize(new string('a', 100));
        result.Length.ShouldBe(64);
        ToolNames.Valid.IsMatch(result).ShouldBeTrue();
    }
}
