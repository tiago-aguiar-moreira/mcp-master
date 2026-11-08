using Xunit;
using System.Text.Json.Nodes;
using McpMaster.Api.Apis.OpenApi;
using Shouldly;

namespace McpMaster.UnitTests.Apis.OpenApi;

public class OpenApiSpecParserTests
{
    [Fact]
    public void Parse_CutoutSpec_FindsGenerateShorts()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Apis", "OpenApi", "Specs", "cutout-v1.json"));

        var ops = OpenApiSpecParser.Parse(json);

        var op = ops.Single(o => o.OperationKey == "generateShorts");
        op.Method.ShouldBe("POST");
        op.PathTemplate.ShouldBe("/api/shorts");
        op.Bindings.ShouldContain(new ParameterBinding("body", ParameterLocation.Body, true));
        var schema = JsonNode.Parse(op.InputSchemaJson)!;
        schema["properties"]!["body"]!.ToJsonString().ShouldContain("highlights");
    }

    [Fact]
    public void Parse_PathAndQueryParams_AreBound()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/items/{id}":{"get":{"operationId":"getItem","parameters":[
          {"name":"id","in":"path","schema":{"type":"string"}},
          {"name":"q","in":"query","description":"busca","schema":{"type":"string"}}]}}}}
        """;

        var op = OpenApiSpecParser.Parse(spec).Single();

        op.Bindings.ShouldBe([
            new ParameterBinding("id", ParameterLocation.Path, true),
            new ParameterBinding("q", ParameterLocation.Query, false)]);
        var schema = JsonNode.Parse(op.InputSchemaJson)!;
        schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["id"]);
        schema["properties"]!["q"]!["description"]!.GetValue<string>().ShouldBe("busca");
    }

    [Fact]
    public void Parse_OperationLevelParamOverridesPathLevel()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/items":{
          "parameters":[{"name":"q","in":"query","required":false,"schema":{"type":"string"}}],
          "get":{"operationId":"list","parameters":[{"name":"q","in":"query","required":true,"schema":{"type":"integer"}}]}}}}
        """;

        var op = OpenApiSpecParser.Parse(spec).Single();

        op.Bindings.ShouldBe([new ParameterBinding("q", ParameterLocation.Query, true)]);
        JsonNode.Parse(op.InputSchemaJson)!["properties"]!["q"]!["type"]!.GetValue<string>().ShouldBe("integer");
    }

    [Fact]
    public void Parse_NoOperationId_UsesMethodAndPath()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/a/{b}":{"get":{"parameters":[{"name":"b","in":"path","schema":{"type":"string"}}]}}}}
        """;

        var op = OpenApiSpecParser.Parse(spec).Single();

        op.OperationKey.ShouldBe("GET /a/{b}");
        op.SuggestedName.ShouldBe("get_a_b");
    }

    [Fact]
    public void Parse_MultipartOnlyBody_IsUnsupported()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/up":{"post":{"operationId":"up","requestBody":{"content":{"multipart/form-data":{"schema":{"type":"object"}}}}}}}}
        """;

        var op = OpenApiSpecParser.Parse(spec).Single();

        op.UnsupportedReason.ShouldBe("Corpo multipart/form-data não suportado");
    }

    [Fact]
    public void Parse_CyclicRef_DoesNotOverflow()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/n":{"post":{"operationId":"n","requestBody":{"required":true,"content":{"application/json":{"schema":{"$ref":"#/components/schemas/Node"}}}}}}},
         "components":{"schemas":{"Node":{"type":"object","properties":{"child":{"$ref":"#/components/schemas/Node"}}}}}}
        """;

        var op = OpenApiSpecParser.Parse(spec).Single();

        var child = JsonNode.Parse(op.InputSchemaJson)!["properties"]!["body"]!["properties"]!["child"]!;
        child["type"]!.GetValue<string>().ShouldBe("object");
        child["properties"].ShouldBeNull();
    }

    [Fact]
    public void Parse_Yaml_Throws()
    {
        var ex = Should.Throw<OpenApiParseException>(() => OpenApiSpecParser.Parse("openapi: 3.0.0"));
        ex.Message.ShouldBe("Só specs OpenAPI em JSON são suportadas");
    }

    [Fact]
    public void Parse_MissingPaths_Throws() =>
        Should.Throw<OpenApiParseException>(() => OpenApiSpecParser.Parse("""{"openapi":"3.0.0"}"""));

    [Fact]
    public void Parse_DuplicateParamNames_IsUnsupported()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/x":{"post":{"operationId":"x",
          "parameters":[{"name":"body","in":"query","schema":{"type":"string"}}],
          "requestBody":{"content":{"application/json":{"schema":{"type":"object"}}}}}}}}
        """;

        OpenApiSpecParser.Parse(spec).Single().UnsupportedReason.ShouldBe("Parâmetros com nomes repetidos: body");
    }

    [Fact]
    public void Parse_DescriptionJoinsSummaryAndDescription()
    {
        const string spec = """
        {"openapi":"3.0.0","paths":{"/x":{"get":{"operationId":"x","summary":"S","description":"D"}}}}
        """;

        OpenApiSpecParser.Parse(spec).Single().Description.ShouldBe("S\n\nD");
    }
}
