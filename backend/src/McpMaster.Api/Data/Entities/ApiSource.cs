namespace McpMaster.Api.Data.Entities;

/// <summary>API REST de origem (importada de um OpenAPI) cujas operações viram tools MCP.</summary>
public class ApiSource
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string? SpecUrl { get; set; }
    public string? CredentialHeaderName { get; set; }

    /// <summary>Valor da credencial já protegido (Data Protection); nunca em texto puro.</summary>
    public string? CredentialValueProtected { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastImportedAt { get; set; }
    public List<ApiOperation> Operations { get; set; } = [];
}
