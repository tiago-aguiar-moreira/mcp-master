namespace McpMaster.Api.Data.Entities;

/// <summary>Vínculo N:N entre servidor MCP e operação.</summary>
public class McpServerOperation
{
    public Guid McpServerId { get; set; }
    public Guid ApiOperationId { get; set; }
    public ApiOperation ApiOperation { get; set; } = null!;
}
