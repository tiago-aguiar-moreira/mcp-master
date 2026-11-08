using McpMaster.Api.Servers;
using Shouldly;
using Xunit;

namespace McpMaster.UnitTests.Servers;

public class TokenHasherTests
{
    [Fact]
    public void NewToken_HasPrefix_AndIsUnique()
    {
        var a = TokenHasher.NewToken();
        var b = TokenHasher.NewToken();

        a.ShouldStartWith("mcpm_");
        a.Length.ShouldBe("mcpm_".Length + 43); // 32 bytes em Base64Url sem padding
        a.ShouldNotContain("=");
        a.ShouldNotContain("+");
        a.ShouldNotContain("/");
        a.ShouldNotBe(b);
    }

    [Fact]
    public void Hash_IsLowercaseSha256Hex()
    {
        // SHA-256("abc")
        TokenHasher.Hash("abc").ShouldBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [Fact]
    public void Matches_TrueForSameToken_FalseOtherwise()
    {
        var token = TokenHasher.NewToken();
        var hash = TokenHasher.Hash(token);

        TokenHasher.Matches(token, hash).ShouldBeTrue();
        TokenHasher.Matches(token + "x", hash).ShouldBeFalse();
        TokenHasher.Matches(TokenHasher.NewToken(), hash).ShouldBeFalse();
        TokenHasher.Matches(token, "nao-e-hex").ShouldBeFalse();
    }
}
