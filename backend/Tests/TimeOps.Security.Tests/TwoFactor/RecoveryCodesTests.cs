using TimeOps.Security.TwoFactor;
using Xunit;

namespace TimeOps.Security.Tests.TwoFactor;

/// <summary>docs/security.md SEC-22: the codes that replace the app once each.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RecoveryCodesTests
{
    [Fact]
    public void Create_ReturnsTenDifferentCodes()
    {
        var codes = RecoveryCodes.Create();

        Assert.Equal(RecoveryCodes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){3}$", code));
    }

    [Theory]
    [InlineData("abcd-1234-efgh-5678")]
    [InlineData("ABCD1234EFGH5678")]
    [InlineData(" abcd 1234 efgh 5678 ")]
    public void Hash_IsTheSameForEveryWayToTypeACode(string typed) =>
        Assert.Equal(RecoveryCodes.Hash("ABCD-1234-EFGH-5678"), RecoveryCodes.Hash(typed));

    [Fact]
    public void Hash_DoesNotShowTheCode()
    {
        var hash = RecoveryCodes.Hash("ABCD-1234-EFGH-5678");

        Assert.Equal(RecoveryCodes.HashLength, hash.Length);
        Assert.NotEqual(hash, RecoveryCodes.Hash("ABCD-1234-EFGH-5679"));
    }
}
