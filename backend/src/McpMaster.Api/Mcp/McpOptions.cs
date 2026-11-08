namespace McpMaster.Api.Mcp;

public sealed class McpOptions
{
    /// <summary>Máximo de caracteres de resposta repassados ao cliente MCP.</summary>
    public int MaxResponseChars { get; set; } = 50000;

    /// <summary>Máximo de caracteres da resposta guardados no log da chamada.</summary>
    public int LogExcerptChars { get; set; } = 8000;
}
