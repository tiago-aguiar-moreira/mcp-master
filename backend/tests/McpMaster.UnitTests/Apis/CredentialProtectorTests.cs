using McpMaster.Api.Apis;
using Microsoft.AspNetCore.DataProtection;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Apis;

public class CredentialProtectorTests
{
    private static CredentialProtector Create() => new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Protect_ThenUnprotect_RoundTrips()
    {
        var protector = Create();

        var protectedValue = protector.Protect("s3cr3t-token");

        protector.Unprotect(protectedValue).ShouldBe("s3cr3t-token");
    }

    [Fact]
    public void Protect_DoesNotContainPlaintext()
    {
        var protectedValue = Create().Protect("s3cr3t-token");

        protectedValue.ShouldNotContain("s3cr3t-token");
    }
}
