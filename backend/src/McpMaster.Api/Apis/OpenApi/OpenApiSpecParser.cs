using System.Text.Json;
using System.Text.Json.Nodes;

namespace McpMaster.Api.Apis.OpenApi;

public sealed class OpenApiParseException(string message) : Exception(message);

/// <summary>Converte uma spec OpenAPI (JSON, 3.0/3.1) em operações prontas para virar tools MCP.</summary>
public static class OpenApiSpecParser
{
    private static readonly string[] Methods = ["get", "post", "put", "patch", "delete"];
    private const string RefPrefix = "#/components/";
    private static readonly string[] RefSections = ["schemas", "parameters", "requestBodies"];

    public static IReadOnlyList<ParsedOperation> Parse(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            throw new OpenApiParseException("Só specs OpenAPI em JSON são suportadas");
        }

        if (root is not JsonObject doc || doc["openapi"] is null)
            throw new OpenApiParseException("Spec inválida: campo 'openapi' ausente");
        if (doc["paths"] is not JsonObject paths)
            throw new OpenApiParseException("Spec inválida: campo 'paths' ausente");

        var result = new List<ParsedOperation>();
        foreach (var (path, pathNode) in paths)
        {
            if (pathNode is not JsonObject pathItem) continue;
            foreach (var method in Methods)
            {
                if (pathItem[method] is JsonObject op)
                    result.Add(ParseOperation(doc, path, pathItem, method, op));
            }
        }
        return result;
    }

    private static ParsedOperation ParseOperation(JsonObject doc, string path, JsonObject pathItem, string method, JsonObject op)
    {
        var upperMethod = method.ToUpperInvariant();
        var operationId = Str(op["operationId"]);
        var key = operationId ?? $"{upperMethod} {path}";
        var name = ToolNames.Sanitize(operationId ?? $"{method}_{path}");

        var parts = new[] { Str(op["summary"]), Str(op["description"]) }.Where(s => !string.IsNullOrEmpty(s)).ToList();
        var description = parts.Count > 0 ? string.Join("\n\n", parts) : null;

        // Parâmetros: nível do path, sobrescritos pelos da operação por (name, in).
        var merged = new List<(string Name, string In, JsonObject Node)>();
        foreach (var source in new[] { pathItem["parameters"], op["parameters"] })
        {
            if (source is not JsonArray arr) continue;
            foreach (var item in arr)
            {
                if (Resolve(doc, item) is not JsonObject p) continue;
                var pName = Str(p["name"]);
                var pIn = Str(p["in"]);
                if (pName is null || pIn is null) continue;
                var idx = merged.FindIndex(m => m.Name == pName && m.In == pIn);
                if (idx >= 0) merged[idx] = (pName, pIn, p);
                else merged.Add((pName, pIn, p));
            }
        }

        var bindings = new List<ParameterBinding>();
        var properties = new JsonObject();
        var required = new JsonArray();
        var duplicates = new List<string>();

        void Add(string propName, ParameterLocation location, bool isRequired, JsonNode schema)
        {
            if (properties.ContainsKey(propName))
            {
                if (!duplicates.Contains(propName)) duplicates.Add(propName);
                return;
            }
            bindings.Add(new ParameterBinding(propName, location, isRequired));
            properties[propName] = schema;
            if (isRequired) required.Add(propName);
        }

        foreach (var (pName, pIn, p) in merged)
        {
            ParameterLocation? location = pIn switch
            {
                "path" => ParameterLocation.Path,
                "query" => ParameterLocation.Query,
                "header" => ParameterLocation.Header,
                _ => null, // cookie e desconhecidos são ignorados
            };
            if (location is null) continue;

            var isRequired = location == ParameterLocation.Path || Bool(p["required"]);
            JsonNode schema = InlineRefs(doc, p["schema"], []) ?? new JsonObject();
            if (Str(p["description"]) is { } d && schema is JsonObject so) so["description"] = d;
            Add(pName, location.Value, isRequired, schema);
        }

        string? unsupported = null;
        if (Resolve(doc, op["requestBody"]) is JsonObject body && body["content"] is JsonObject content)
        {
            var jsonType = content.Select(kv => kv.Key).FirstOrDefault(IsJsonContentType);
            if (jsonType is not null)
            {
                JsonNode schema = InlineRefs(doc, content[jsonType]?["schema"], []) ?? new JsonObject();
                Add("body", ParameterLocation.Body, Bool(body["required"]), schema);
            }
            else if (content.Count > 0)
            {
                unsupported = $"Corpo {content.First().Key} não suportado";
            }
        }

        if (duplicates.Count > 0)
            unsupported = $"Parâmetros com nomes repetidos: {string.Join(", ", duplicates)}";

        var inputSchema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
        };

        return new ParsedOperation(key, upperMethod, path, name, description,
            inputSchema.ToJsonString(), bindings, unsupported);
    }

    private static bool IsJsonContentType(string contentType)
    {
        var mediaType = contentType.Split(';')[0].Trim().ToLowerInvariant();
        return mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal);
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Bool(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Resolve um nó que pode ser um $ref local; outros nós voltam como estão. Ciclos/ausentes viram null.</summary>
    private static JsonNode? Resolve(JsonObject doc, JsonNode? node, HashSet<string>? seen = null)
    {
        if (node is not JsonObject obj || Str(obj["$ref"]) is not { } r) return node;
        seen ??= [];
        if (!seen.Add(r)) return null;
        var target = Lookup(doc, r);
        return target is null ? null : Resolve(doc, target, seen);
    }

    private static JsonNode? Lookup(JsonObject doc, string reference)
    {
        if (!reference.StartsWith(RefPrefix, StringComparison.Ordinal)) return null;
        var segments = reference[RefPrefix.Length..].Split('/');
        if (segments.Length < 2 || !RefSections.Contains(segments[0])) return null;
        JsonNode? current = doc["components"];
        foreach (var seg in segments)
        {
            var name = seg.Replace("~1", "/").Replace("~0", "~");
            current = current is JsonObject o ? o[name] : null;
            if (current is null) return null;
        }
        return current;
    }

    /// <summary>Clona o schema inlinando $refs locais; ciclos viram {"type":"object"}, refs externos {}.</summary>
    private static JsonNode? InlineRefs(JsonObject doc, JsonNode? node, HashSet<string> stack)
    {
        switch (node)
        {
            case JsonObject obj:
                if (Str(obj["$ref"]) is { } r)
                {
                    if (stack.Contains(r)) return new JsonObject { ["type"] = "object" };
                    var target = r.StartsWith(RefPrefix, StringComparison.Ordinal) ? Lookup(doc, r) : null;
                    if (target is null) return new JsonObject();
                    stack.Add(r);
                    try { return InlineRefs(doc, target, stack); }
                    finally { stack.Remove(r); }
                }
                var copy = new JsonObject();
                foreach (var (k, v) in obj) copy[k] = InlineRefs(doc, v, stack);
                return copy;
            case JsonArray arr:
                var list = new JsonArray();
                foreach (var v in arr) list.Add(InlineRefs(doc, v, stack));
                return list;
            case null:
                return null;
            default:
                return node.DeepClone();
        }
    }
}
