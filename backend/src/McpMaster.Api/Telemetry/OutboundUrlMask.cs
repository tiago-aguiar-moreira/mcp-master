using System.Text.RegularExpressions;

namespace McpMaster.Api.Telemetry;

/// <summary>
/// URL que a telemetria registra no lugar da URL real de uma tool call. Os parâmetros de caminho são argumentos da tool
/// (nome, telefone, id), sem nada que os distinga do resto do caminho: saem como <c>***</c>, a partir do template.
/// Vale para o fluxo assíncrono da chamada, onde a atividade do HttpClient começa e termina.
/// </summary>
public static partial class OutboundUrlMask
{
    private static readonly AsyncLocal<string?> Value = new();

    public static string? Current => Value.Value;

    public static IDisposable Use(string baseUrl, string pathTemplate, string query)
    {
        Value.Value = baseUrl.TrimEnd('/') + Placeholder().Replace(pathTemplate, "***") + query;
        return new Reset();
    }

    private sealed class Reset : IDisposable
    {
        public void Dispose() => Value.Value = null;
    }

    [GeneratedRegex(@"\{[^{}/]+\}")]
    private static partial Regex Placeholder();
}
