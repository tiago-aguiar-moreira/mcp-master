using System.Text.Json;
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
                InputSchema = JsonElement.Parse(op.InputSchemaJson)
            })]
        };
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
