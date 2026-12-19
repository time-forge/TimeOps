using TimeOps.Domains.Entities;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.UnitTests.Features.Users;

/// <summary>The two-factor setup rules of <see cref="UserTwoFactor"/>: a key counts only once a code confirmed it in time.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class UserTwoFactorTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ConfirmSetup_WithoutASetup_Throws()
    {
        var factor = new UserTwoFactor(Guid.NewGuid());

        Assert.False(factor.HasPendingSetup(Now));
        Assert.Throws<InvalidOperationException>(() => factor.ConfirmSetup(1, Now));
        Assert.Null(factor.KeyCiphertext);
    }

    [Fact]
    public void ConfirmSetup_AtItsExpiry_Throws_AndKeepsTheConfirmedKey()
    {
        var factor = new UserTwoFactor(Guid.NewGuid());
        factor.BeginSetup("dp1:first", Now);
        factor.ConfirmSetup(1, Now.AddMinutes(1));
        factor.BeginSetup("dp1:second", Now);

        Assert.Throws<InvalidOperationException>(() => factor.ConfirmSetup(2, Now + UserTwoFactor.SetupLifetime));

        Assert.Equal(("dp1:first", 1L), (factor.KeyCiphertext, factor.LastUsedStep));
    }

    [Fact]
    public void New_WithoutUser_OrWithAPlainCode_Throws()
    {
        Assert.Throws<ArgumentException>(() => new UserTwoFactor(Guid.Empty));
        Assert.Throws<ArgumentException>(() => new UserRecoveryCode(Guid.Empty, new string('a', UserRecoveryCode.CodeHashLength)));
        Assert.Throws<ArgumentException>(() => new UserRecoveryCode(Guid.NewGuid(), "ABCD-1234")); // the code itself, not its hash
    }
}
