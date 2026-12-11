namespace McpMaster.Api.Apis;

public sealed record ApiRequest(
    string? Name,
    string? BaseUrl,
    string? SpecUrl,
    string? CredentialHeaderName,
    string? CredentialValue,
    int? TimeoutSeconds);

public sealed record ApiResponse(
    Guid Id,
    string Name,
    string BaseUrl,
    string? SpecUrl,
    bool HasCredential,
    string? CredentialHeaderName,
    int TimeoutSeconds,
    DateTime? LastImportedAt,
    int OperationCount,
    int EnabledCount);

public sealed record ImportRequest(string? SpecJson);

public sealed record OperationResponse(
    Guid Id,
    string OperationKey,
    string Method,
    string PathTemplate,
    string ToolName,
    string? ToolDescription,
    string ImportedName,
    string? ImportedDescription,
    string? CustomName,
    string? CustomDescription,
    bool Enabled,
    bool RemovedFromSpec,
    string? UnsupportedReason,
    bool RequiresApproval);

public sealed record PatchOperationRequest(bool? Enabled, string? CustomName, string? CustomDescription, bool? RequiresApproval);
