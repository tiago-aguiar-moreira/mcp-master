using McpMaster.Api.Data.Entities;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests;

public class ApiOperationTests
{
    [Fact]
    public void ToolName_PrefersCustomNameOverImportedName()
    {
        var op = new ApiOperation { ImportedName = "listPets" };
        op.ToolName.ShouldBe("listPets");

        op.CustomName = "listar_pets";
        op.ToolName.ShouldBe("listar_pets");
    }
}
