using System.Text;
using System.Text.Json;
using McpMaster.Api.Apis.OpenApi;

namespace McpMaster.Api.Mcp;

public sealed record ToolRequestBuildResult(HttpRequestMessage? Request, string? Error);

public static class ToolRequestBuilder
{
    public static ToolRequestBuildResult Build(
        string baseUrl,
        string method,
        string pathTemplate,
        IReadOnlyList<ParameterBinding> bindings,
        IReadOnlyDictionary<string, JsonElement>? arguments)
    {
        var path = pathTemplate;
        var query = new List<string>();
        var headers = new List<(string Name, string Value)>();
        JsonElement? body = null;

        foreach (var binding in bindings)
        {
            JsonElement value = default;
            var present = arguments is not null
                && arguments.TryGetValue(binding.Name, out value)
                && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

            if (!present)
            {
                if (binding.Required)
                    return new ToolRequestBuildResult(null, $"Parâmetro obrigatório ausente: {binding.Name}");
                continue;
            }

            switch (binding.In)
            {
                case ParameterLocation.Path:
                    var pathValue = ToText(value);
                    // Uri.EscapeDataString não codifica ".", e "." / ".." seriam colapsados pelo Uri.
                    if (pathValue is "." or "..")
                        return new ToolRequestBuildResult(null, $"Valor inválido para o parâmetro de caminho {binding.Name}: {pathValue}");
                    path = path.Replace("{" + binding.Name + "}", Uri.EscapeDataString(pathValue));
                    break;
                case ParameterLocation.Query:
                    var name = Uri.EscapeDataString(binding.Name);
                    if (value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in value.EnumerateArray())
                            query.Add($"{name}={Uri.EscapeDataString(ToText(item))}");
                    }
                    else
                    {
                        query.Add($"{name}={Uri.EscapeDataString(ToText(value))}");
                    }
                    break;
                case ParameterLocation.Header:
                    headers.Add((binding.Name, ToText(value)));
                    break;
                case ParameterLocation.Body:
                    body = value;
                    break;
            }
        }

        var unbound = System.Text.RegularExpressions.Regex.Match(path, @"\{([^{}/]+)\}");
        if (unbound.Success)
            return new ToolRequestBuildResult(null, $"Parâmetro de caminho sem valor: {unbound.Groups[1].Value}");

        var url = baseUrl.TrimEnd('/') + path + (query.Count > 0 ? "?" + string.Join('&', query) : "");
        var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), url);
        foreach (var (headerName, headerValue) in headers)
            request.Headers.TryAddWithoutValidation(headerName, headerValue);
        if (body is { } json)
            request.Content = new StringContent(json.GetRawText(), Encoding.UTF8, "application/json");

        return new ToolRequestBuildResult(request, null);
    }

    private static string ToText(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
}
