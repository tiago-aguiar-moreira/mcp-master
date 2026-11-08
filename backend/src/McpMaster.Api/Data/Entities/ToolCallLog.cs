namespace McpMaster.Api.Data.Entities;

/// <summary>Registro de uma chamada de tool; sobrevive à exclusão do servidor (McpServerId vira nulo).</summary>
public class ToolCallLog
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public Guid? McpServerId { get; set; }
    public string ServerSlug { get; set; } = "";
    public string ToolName { get; set; } = "";
    public string ArgumentsJson { get; set; } = "{}";
    public string? HttpMethod { get; set; }
    public string? Url { get; set; }
    public int? StatusCode { get; set; }
    public int DurationMs { get; set; }
    public bool IsError { get; set; }
    public string? ResponseExcerpt { get; set; }
}
