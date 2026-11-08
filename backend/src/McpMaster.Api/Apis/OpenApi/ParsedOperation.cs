namespace McpMaster.Api.Apis.OpenApi;

public sealed record ParsedOperation(
    string OperationKey,
    string Method,
    string PathTemplate,
    string SuggestedName,
    string? Description,
    string InputSchemaJson,
    IReadOnlyList<ParameterBinding> Bindings,
    string? UnsupportedReason);
