namespace McpMaster.Api.Apis.OpenApi;

public enum ParameterLocation { Path, Query, Header, Body }

public sealed record ParameterBinding(string Name, ParameterLocation In, bool Required);
