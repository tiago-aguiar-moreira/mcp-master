using Microsoft.AspNetCore.DataProtection;

namespace McpMaster.Api.Apis;

/// <summary>Cifra e decifra credenciais de APIs downstream antes de persistir.</summary>
public interface ICredentialProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

public sealed class CredentialProtector(IDataProtectionProvider provider) : ICredentialProtector
{
    private const string Purpose = "McpMaster.ApiCredential";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);
}
