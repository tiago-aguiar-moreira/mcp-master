using System.Text.Json;
using System.Text.Json.Serialization;

namespace McpMaster.Api.Apis.OpenApi;

/// <summary>
/// Formato único de (de)serialização de <c>ApiOperation.BindingsJson</c>: camelCase, enums como string.
/// A importação grava com <see cref="Serialize"/> e a execução de tools (Task 5) deve ler com <see cref="Deserialize"/>.
/// </summary>
public static class BindingsSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize(IReadOnlyList<ParameterBinding> bindings) =>
        JsonSerializer.Serialize(bindings, Options);

    public static IReadOnlyList<ParameterBinding> Deserialize(string json) =>
        JsonSerializer.Deserialize<List<ParameterBinding>>(json, Options) ?? [];
}
