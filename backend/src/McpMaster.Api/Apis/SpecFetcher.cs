using McpMaster.Api.Data.Entities;

namespace McpMaster.Api.Apis;

public sealed class SpecFetchException(string message) : Exception(message);

public sealed class SpecFetcher(IHttpClientFactory httpClientFactory, ICredentialProtector protector)
{
    public async Task<string> FetchAsync(ApiSource api, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(api.SpecUrl))
            throw new SpecFetchException("A API não tem specUrl configurada; envie o specJson.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(api.TimeoutSeconds));

        using var request = new HttpRequestMessage(HttpMethod.Get, api.SpecUrl);
        if (!string.IsNullOrWhiteSpace(api.CredentialHeaderName) && api.CredentialValueProtected is not null)
            request.Headers.TryAddWithoutValidation(api.CredentialHeaderName, protector.Unprotect(api.CredentialValueProtected));

        try
        {
            using var response = await httpClientFactory.CreateClient("spec").SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new SpecFetchException($"Falha ao baixar a spec: HTTP {(int)response.StatusCode}");
            return await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SpecFetchException("Falha ao baixar a spec: tempo esgotado.");
        }
        catch (HttpRequestException)
        {
            throw new SpecFetchException("Falha ao baixar a spec: não foi possível conectar.");
        }
    }
}
