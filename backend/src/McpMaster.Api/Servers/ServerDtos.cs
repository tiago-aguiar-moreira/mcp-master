namespace McpMaster.Api.Servers;

public sealed record CreateServerRequest(string? Slug, string? Name, string? Instructions);

public sealed record UpdateServerRequest(string? Name, string? Instructions, bool Enabled);

public sealed record LinkOperationsRequest(Guid[]? OperationIds);

public sealed record ServerSummaryResponse(Guid Id, string Slug, string Name, bool Enabled, bool HasToken, int ToolCount);

public sealed record ServerResponse(
    Guid Id, string Slug, string Name, string? Instructions, bool Enabled, bool HasToken, Guid[] OperationIds);

public sealed record TokenResponse(string Token);
