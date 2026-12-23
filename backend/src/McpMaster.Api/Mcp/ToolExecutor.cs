using System.Diagnostics;
using System.Text.Json;
using McpMaster.Api.Apis;
using McpMaster.Api.Apis.OpenApi;
using McpMaster.Api.Data.Entities;
using McpMaster.Api.Logs;
using McpMaster.Api.Telemetry;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace McpMaster.Api.Mcp;

/// <summary>Executa uma chamada de tool contra a API downstream e sempre registra o log.</summary>
public sealed class ToolExecutor(
    IHttpClientFactory httpClientFactory,
    ICredentialProtector protector,
    IToolCallLogWriter logWriter,
    IOptions<McpOptions> options,
    ILogger<ToolExecutor>? logger = null)
{
    private readonly McpOptions _options = options.Value;

    public async Task<CallToolResult> ExecuteAsync(
        McpServer server,
        ApiOperation op,
        IReadOnlyDictionary<string, JsonElement>? args,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var api = op.ApiSource;
        var log = new ToolCallLog
        {
            At = DateTime.UtcNow,
            McpServerId = server.Id,
            ServerSlug = server.Slug,
            ToolName = op.ToolName,
            ArgumentsJson = JsonSerializer.Serialize(args ?? new Dictionary<string, JsonElement>()),
            HttpMethod = op.Method
        };

        string text;
        var isError = true;
        try
        {
            // Um header do spec com o nome da credencial nunca é aceito do LLM: só vale o valor configurado.
            var bindings = BindingsSerializer.Deserialize(op.BindingsJson)
                .Where(b => !IsCredentialHeader(b, api.CredentialHeaderName))
                .ToList();
            var built = ToolRequestBuilder.Build(api.BaseUrl, op.Method, op.PathTemplate, bindings, args);
            if (built.Request is null)
            {
                text = built.Error ?? "Falha ao montar a requisição.";
            }
            else
            {
                using var request = built.Request;
                log.Url = request.RequestUri?.ToString();
                if (!string.IsNullOrWhiteSpace(api.CredentialHeaderName) && api.CredentialValueProtected is not null)
                    request.Headers.TryAddWithoutValidation(api.CredentialHeaderName, protector.Unprotect(api.CredentialValueProtected));

                using var mask = OutboundUrlMask.Use(api.BaseUrl, op.PathTemplate, request.RequestUri?.Query ?? "");
                (text, isError) = await SendAsync(request, op, api, log, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelamento pelo chamador: registra e repassa.
            log.IsError = true;
            log.DurationMs = (int)stopwatch.ElapsedMilliseconds;
            log.ResponseExcerpt = "Chamada cancelada pelo cliente";
            await WriteLogAsync(log);
            throw;
        }
        catch (Exception ex)
        {
            // Nunca vira erro de protocolo; a mensagem de CryptographicException não é repassada.
            // Sem a exceção: a mensagem pode citar argumento ou resposta, e os logs são exportados.
            logger?.LogError("Erro interno ao executar a tool {ToolName}: {ErrorType}", log.ToolName, ex.GetType().Name);
            text = ex is System.Security.Cryptography.CryptographicException
                ? "Não foi possível ler a credencial da API; cadastre-a novamente."
                : $"Erro interno ao executar {op.Method} {op.PathTemplate}: {ex.Message}";
        }

        log.IsError = isError;
        log.DurationMs = (int)stopwatch.ElapsedMilliseconds;
        log.ResponseExcerpt = Truncate(text, _options.LogExcerptChars);
        await WriteLogAsync(log);

        return new CallToolResult
        {
            IsError = isError,
            Content = [new TextContentBlock { Text = text }]
        };
    }

    private async Task<(string Text, bool IsError)> SendAsync(
        HttpRequestMessage request, ApiOperation op, ApiSource api, ToolCallLog log, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(api.TimeoutSeconds));

        try
        {
            using var response = await httpClientFactory.CreateClient("downstream")
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            log.StatusCode = status;
            var reason = response.ReasonPhrase ?? response.StatusCode.ToString();

            if (status >= 300)
            {
                var body = await response.Content.ReadAsStringAsync(timeout.Token);
                var errorText = Limit($"HTTP {status} {reason}\n{body}");
                if (response.Headers.Location is { } location)
                    errorText += $"\nRedirecionamento para {location} não seguido";
                return (errorText, true);
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!IsTextual(mediaType))
            {
                var length = response.Content.Headers.ContentLength?.ToString() ?? "desconhecido";
                return ($"A operação devolveu conteúdo binário ({mediaType}, {length} bytes), que não é repassado.", false);
            }

            var content = await response.Content.ReadAsStringAsync(timeout.Token);
            return (Limit(content), false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ($"Tempo limite de {api.TimeoutSeconds}s excedido ao chamar {op.Method} {op.PathTemplate}", true);
        }
        catch (HttpRequestException ex)
        {
            return ($"Falha de rede ao chamar {op.Method} {op.PathTemplate}: {ex.Message}", true);
        }
    }

    internal static bool IsCredentialHeader(ParameterBinding binding, string? credentialHeaderName) =>
        !string.IsNullOrWhiteSpace(credentialHeaderName)
        && binding.In == ParameterLocation.Header
        && string.Equals(binding.Name, credentialHeaderName, StringComparison.OrdinalIgnoreCase);

    private static bool IsTextual(string? mediaType) =>
        mediaType is null
        || mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
        || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)
        || mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);

    private string Limit(string text) =>
        text.Length <= _options.MaxResponseChars
            ? text
            : text[.._options.MaxResponseChars]
                + $"\n\n[resposta truncada: {_options.MaxResponseChars} de {text.Length} caracteres]";

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private async Task WriteLogAsync(ToolCallLog log)
    {
        try
        {
            await logWriter.WriteAsync(log, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogError("Falha ao gravar o log da chamada da tool {ToolName}: {ErrorType}", log.ToolName, ex.GetType().Name);
        }
    }
}
