namespace McpMaster.Api.Data.Entities;

/// <summary>Servidor MCP exposto em /mcp/{slug}, com um subconjunto de operações.</summary>
public class McpServer
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Instructions { get; set; }
    public string? TokenHash { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public List<McpServerOperation> Operations { get; set; } = [];
}
