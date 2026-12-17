using TimeOps.Security.TwoFactor;
using Xunit;

namespace TimeOps.Security.Tests.TwoFactor;

/// <summary>docs/security.md SEC-22: codes of authenticator apps.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class TotpTests
{
    /// <summary>The RFC's key "12345678901234567890" in Base32.</summary>
    private const string RfcKey = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    private static readonly DateTime Now = new(2026, 12, 17, 10, 0, 10, DateTimeKind.Utc);
    private static readonly long Step = Totp.StepAt(Now);

    /// <summary>RFC 6238 appendix B, SHA-1; the last six of its eight digits.</summary>
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void Compute_MatchesTheRfc(long unixSeconds, string code)
    {
        var step = Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime);

        Assert.Equal(code, Totp.Compute(RfcKey, step));
    }

    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Match_AcceptsOneStepAround(int offset, bool accepted)
    {
        var match = Totp.Match(RfcKey, Totp.Compute(RfcKey, Step + offset), Now, lastUsedStep: null);

        Assert.Equal(accepted ? Step + offset : null, match);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void Match_RefusesAUsedStepAndEarlierOnes(int lastUsedOffset, bool accepted)
    {
        var match = Totp.Match(RfcKey, Totp.Compute(RfcKey, Step), Now, Step + lastUsedOffset);

        Assert.Equal(accepted, match is not null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abcdef")]
    [InlineData("１２３４５６")]
    public void Match_RefusesAnythingElse(string code) =>
        Assert.Null(Totp.Match(RfcKey, code, Now, lastUsedStep: null));

    [Fact]
    public void Match_IgnoresSpaces()
    {
        var code = Totp.Compute(RfcKey, Step);

        Assert.Equal(Step, Totp.Match(RfcKey, $" {code[..3]} {code[3..]} ", Now, lastUsedStep: null));
    }

    [Fact]
    public void CreateKey_IsA160BitKeyOfItsOwn()
    {
        var (key, other) = (Totp.CreateKey(), Totp.CreateKey());

        Assert.Matches("^[A-Z2-7]{32}$", key);
        Assert.NotEqual(key, other);
        Assert.NotEqual(Totp.Compute(key, Step) + Totp.Compute(key, Step + 1), Totp.Compute(other, Step) + Totp.Compute(other, Step + 1));
    }

    [Fact]
    public void CreateUri_EscapesTheNames() =>
        Assert.Equal(
            $"otpauth://totp/Time%20Ops:a%2Bb%26c%40example.com?secret={RfcKey}&issuer=Time%20Ops&digits=6&period=30",
            Totp.CreateUri("Time Ops", "a+b&c@example.com", RfcKey));
}
