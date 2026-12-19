using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.DomainNames;

/// <summary>The invariants <see cref="BaseDomain"/> and <see cref="Hostname"/> keep by themselves.</summary>
public sealed class BaseDomainGuardTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static BaseDomain New(string name, bool isDefault = false) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Hostname.Parse(name), isDefault, "tester", Now);

    /// <summary>A hostname of exactly <paramref name="length"/> characters.</summary>
    private static string HostOf(int length)
    {
        var name = string.Join('.', Enumerable.Repeat(new string('a', 49), length / 50 + 1));
        return name[^length..];
    }

    [Fact]
    public void New_NoRoomForALabel_OrSslip_Throws()
    {
        Assert.Equal(BaseDomain.NameMaxLength, New(HostOf(BaseDomain.NameMaxLength)).Name.Length);
        Assert.Throws<ArgumentException>(() => New(HostOf(BaseDomain.NameMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => New("apps.203-0-113-10" + Hostname.SslipSuffix));
    }

    [Fact]
    public void SetDefault_Unchanged_IsNotAnUpdate()
    {
        var domain = New("apps.example.com", isDefault: true);

        domain.SetDefault(true, "other", Now);
        Assert.Null(domain.UpdatedBy);

        domain.SetDefault(false, "other", Now);
        Assert.Equal((false, "other"), (domain.IsDefault, domain.UpdatedBy));
    }

    [Fact]
    public void Hostname_Missing_IsRequired_AndParseThrows()
    {
        Assert.False(Hostname.TryParse(null, out _, out var problem));
        Assert.Equal(Hostname.EmptyProblem, problem);
        Assert.Throws<ArgumentException>(() => Hostname.Parse("not a host"));
    }

    /// <summary>The limit is on the punycode name: what DNS carries, longer than what was typed.</summary>
    [Fact]
    public void Hostname_TooLongOnlyAsPunycode_IsRefused()
    {
        var typed = string.Join('.', Enumerable.Repeat(new string('a', 20) + "é", 11)) + ".com";
        Assert.True(typed.Length <= Hostname.MaxLength);

        Assert.False(Hostname.TryParse(typed, out _, out _));
    }
}
