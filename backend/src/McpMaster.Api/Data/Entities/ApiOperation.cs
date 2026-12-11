namespace McpMaster.Api.Data.Entities;

/// <summary>Operação REST importada, com os campos originais do spec e as customizações do usuário.</summary>
public class ApiOperation
{
    public Guid Id { get; set; }
    public Guid ApiSourceId { get; set; }
    public ApiSource ApiSource { get; set; } = null!;
    public string OperationKey { get; set; } = "";
    public string Method { get; set; } = "";
    public string PathTemplate { get; set; } = "";
    public string ImportedName { get; set; } = "";
    public string? ImportedDescription { get; set; }
    public string InputSchemaJson { get; set; } = "{}";
    public string BindingsJson { get; set; } = "[]";
    public string? CustomName { get; set; }
    public string? CustomDescription { get; set; }
    public bool Enabled { get; set; }
    /// <summary>A tool pede autorização do usuário no cliente MCP antes de executar.</summary>
    public bool RequiresApproval { get; set; }
    public bool RemovedFromSpec { get; set; }
    public string? UnsupportedReason { get; set; }

    public string ToolName => CustomName ?? ImportedName;
    public string? ToolDescription => CustomDescription ?? ImportedDescription;
}
