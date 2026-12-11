using System.Text.Json;
using System.Text.Json.Nodes;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data.Entities;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using McpServer = McpMaster.Api.Data.Entities.McpServer;

namespace McpMaster.Api.Mcp;

/// <summary>
/// Handlers do endpoint MCP stateless <c>/mcp/{slug}</c>. Nada fica em memória entre requisições:
/// servidor, instruções e tools são lidos do banco a cada chamada.
/// </summary>
public static class McpEndpoint
{
    public static async Task ConfigureSessionAsync(HttpContext http, McpServerOptions options, CancellationToken ct)
    {
        var (server, _) = await ResolveAsync(http.RequestServices, ct);
        options.ServerInstructions = server?.Instructions;
    }

    public static async ValueTask<ListToolsResult> ListToolsAsync(
        RequestContext<ListToolsRequestParams> context, CancellationToken ct)
    {
        var (_, tools) = await ResolveAsync(context.Services!, ct);
        return new ListToolsResult
        {
            Tools = [.. tools.Select(op => new Tool
            {
                Name = op.ToolName,
                Description = op.ToolDescription,
                InputSchema = StripCredentialHeader(op),
                // _meta força a confirmação no Claude Code; as annotations são o padrão MCP (ChatGPT).
                Meta = op.RequiresApproval ? new JsonObject { ["anthropic/requiresUserInteraction"] = true } : null,
                Annotations = op.RequiresApproval ? new ToolAnnotations { DestructiveHint = true, ReadOnlyHint = false } : null
            })]
        };
    }

    /// <summary>Remove do schema o header que o servidor injeta como credencial.</summary>
    private static JsonElement StripCredentialHeader(ApiOperation op)
    {
        var credentialHeader = op.ApiSource?.CredentialHeaderName;
        if (string.IsNullOrWhiteSpace(credentialHeader))
            return JsonElement.Parse(op.InputSchemaJson);

        var hidden = BindingsSerializer.Deserialize(op.BindingsJson)
            .Where(b => ToolExecutor.IsCredentialHeader(b, credentialHeader))
            .Select(b => b.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (hidden.Count == 0)
            return JsonElement.Parse(op.InputSchemaJson);

        var schema = System.Text.Json.Nodes.JsonNode.Parse(op.InputSchemaJson)!.AsObject();
        if (schema["properties"] is System.Text.Json.Nodes.JsonObject props)
            foreach (var name in hidden) props.Remove(name);
        if (schema["required"] is System.Text.Json.Nodes.JsonArray required)
            for (var i = required.Count - 1; i >= 0; i--)
                if (required[i]?.GetValue<string>() is { } n && hidden.Contains(n)) required.RemoveAt(i);
        return JsonElement.Parse(schema.ToJsonString());
    }

    public static async ValueTask<CallToolResult> CallToolAsync(
        RequestContext<CallToolRequestParams> context, CancellationToken ct)
    {
        var name = context.Params?.Name ?? "";
        var (server, tools) = await ResolveAsync(context.Services!, ct);
        var op = tools.FirstOrDefault(t => t.ToolName == name);
        if (server is null || op is null)
        {
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = $"Ferramenta não encontrada: {name}" }]
            };
        }

        var executor = context.Services!.GetRequiredService<ToolExecutor>();
        return await executor.ExecuteAsync(server, op, AsReadOnly(context.Params?.Arguments), ct);
    }

    private static Task<(McpServer? Server, IReadOnlyList<ApiOperation> Tools)> ResolveAsync(
        IServiceProvider services, CancellationToken ct)
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
        var slug = http?.GetRouteValue("slug") as string;
        return string.IsNullOrEmpty(slug)
            ? Task.FromResult<(McpServer?, IReadOnlyList<ApiOperation>)>((null, []))
            : services.GetRequiredService<ServerToolResolver>().GetToolsAsync(slug, ct);
    }

    private static IReadOnlyDictionary<string, JsonElement>? AsReadOnly(IDictionary<string, JsonElement>? args) =>
        args switch
        {
            null => null,
            IReadOnlyDictionary<string, JsonElement> ro => ro,
            _ => new Dictionary<string, JsonElement>(args)
        };
}
