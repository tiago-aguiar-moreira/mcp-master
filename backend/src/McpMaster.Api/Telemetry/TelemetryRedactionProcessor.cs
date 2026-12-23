using System.Diagnostics;
using System.Text.RegularExpressions;
using OpenTelemetry;

namespace McpMaster.Api.Telemetry;

/// <summary>
/// Mascara com <c>***</c> os segmentos de caminho que contêm e-mail e todos os valores de query string (busca,
/// assinatura SAS), para que não vão para o Application Insights. Precisa ser registrado antes do exportador.
/// </summary>
public sealed partial class TelemetryRedactionProcessor : BaseProcessor<Activity>
{
    private const string Mask = "***";
    private const string QueryTag = "url.query";

    // Tags de URL que o exportador do Azure Monitor usa para montar a URL da requisição ou da dependência.
    private static readonly string[] UrlTags = ["url.path", "url.full", QueryTag, "http.target", "http.url"];

    public override void OnEnd(Activity activity)
    {
        // Numa tool call, a URL real dá lugar à do template: os argumentos no caminho não têm como ser reconhecidos.
        if (activity.Kind == ActivityKind.Client && activity.Source.Name == "System.Net.Http" && OutboundUrlMask.Current is { } url)
            activity.SetTag("url.full", url);

        foreach (var tag in UrlTags)
        {
            if (activity.GetTagItem(tag) is not string value || value.Length == 0)
                continue;

            // url.query pode vir sem o "?", e aí a tag inteira é query string.
            var redacted = tag == QueryTag && value[0] != '?' ? RedactQuery(value) : Redact(value);
            if (redacted != value)
                activity.SetTag(tag, redacted);
        }
    }

    /// <summary>Mascara os segmentos com <c>@</c> (ou <c>%40</c>) e os valores da query string, mantendo os nomes.</summary>
    public static string Redact(string url)
    {
        var start = url.IndexOf('?');
        if (start >= 0)
            return $"{RedactPath(url[..start])}?{RedactQuery(url[(start + 1)..])}";

        // Sem "?" e sem "/", com "=": é uma query string solta.
        return !url.Contains('/') && url.Contains('=') ? RedactQuery(url) : RedactPath(url);
    }

    private static string RedactPath(string path) => EmailSegment().Replace(path, Mask);

    // Parâmetro sem "=" é todo ele um valor.
    private static string RedactQuery(string query) => string.Join('&', query.Split('&').Select(part =>
    {
        var equals = part.IndexOf('=');
        if (equals >= 0)
            return $"{RedactPath(part[..equals])}={Mask}";
        return part.Length == 0 ? part : Mask;
    }));

    // Um segmento: sem '/', '?' ou '#', contendo '@' ou '%40'.
    [GeneratedRegex(@"[^/?#]*(?:@|%40)[^/?#]*", RegexOptions.IgnoreCase)]
    private static partial Regex EmailSegment();
}
