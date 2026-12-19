using TimeOps.Application.Features.Settings;
using Xunit;

namespace TimeOps.UnitTests.Features.Settings;

/// <summary>
/// The <c>Domains</c> section is validated at start (<see cref="DomainsOptions.IsValid"/>): a value just outside its range must stop
/// the start, the edges must not.
/// </summary>
public sealed class DomainsOptionsTests
{
    public static TheoryData<string, Action<DomainsOptions>> OutOfRange => new()
    {
        { "DNS timeout 0", o => o.DnsTimeoutSeconds = 0 },
        { "DNS timeout 31", o => o.DnsTimeoutSeconds = 31 },
        { "route sync 4", o => o.RouteSyncIntervalSeconds = 4 },
        { "route sync 3601", o => o.RouteSyncIntervalSeconds = 3601 },
        { "certificate check 4", o => o.CertificateCheckIntervalSeconds = 4 },
        { "certificate check 3601", o => o.CertificateCheckIntervalSeconds = 3601 },
        { "issue timeout 0", o => o.CertificateIssueTimeoutMinutes = 0 },
        { "issue timeout 1441", o => o.CertificateIssueTimeoutMinutes = 1441 },
        { "recheck 0", o => o.CertificateRecheckHours = 0 },
        { "recheck 169", o => o.CertificateRecheckHours = 169 },
        { "retry 0", o => o.CertificateRetryMinutes = 0 },
        { "retry 1441", o => o.CertificateRetryMinutes = 1441 },
        { "warning 0", o => o.CertificateWarningDays = 0 },
        { "warning 61", o => o.CertificateWarningDays = 61 },
        { "probe 0", o => o.CertificateProbeTimeoutSeconds = 0 },
        { "probe 61", o => o.CertificateProbeTimeoutSeconds = 61 },
        { "renewal grace 0", o => o.CertificateRenewalGraceDays = 0 },
        { "renewal grace 21", o => o.CertificateRenewalGraceDays = 21 },
        { "resolver is a name", o => o.Resolvers = ["1.1.1.1", "dns.example.com"] },
    };

    [Fact]
    public void Defaults_AreValid() => Assert.True(new DomainsOptions().IsValid());

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public void IsValid_OneValueOutsideItsRange_IsFalse(string _, Action<DomainsOptions> change)
    {
        var options = new DomainsOptions();
        change(options);

        Assert.False(options.IsValid());
    }

    [Fact]
    public void IsValid_EveryValueAtItsEdge_IsTrue()
    {
        var lowest = new DomainsOptions
        {
            DnsTimeoutSeconds = 1, RouteSyncIntervalSeconds = 5, CertificateCheckIntervalSeconds = 5, CertificateIssueTimeoutMinutes = 1,
            CertificateRecheckHours = 1, CertificateRetryMinutes = 1, CertificateWarningDays = 1, CertificateProbeTimeoutSeconds = 1,
            CertificateRenewalGraceDays = 1, Resolvers = ["2001:4860:4860::8888"],
        };
        var highest = new DomainsOptions
        {
            DnsTimeoutSeconds = 30, RouteSyncIntervalSeconds = 3600, CertificateCheckIntervalSeconds = 3600, CertificateIssueTimeoutMinutes = 1440,
            CertificateRecheckHours = 168, CertificateRetryMinutes = 1440, CertificateWarningDays = 60, CertificateProbeTimeoutSeconds = 60,
            CertificateRenewalGraceDays = 20,
        };

        Assert.True(lowest.IsValid());
        Assert.True(highest.IsValid());
    }

    [Fact]
    public void EffectiveResolvers_NoneOrEmpty_AreTheDefaults_OthersAreKept()
    {
        Assert.Equal(DomainsOptions.DefaultResolvers, new DomainsOptions { Resolvers = null }.EffectiveResolvers);
        Assert.Equal(DomainsOptions.DefaultResolvers, new DomainsOptions { Resolvers = [] }.EffectiveResolvers);
        Assert.Equal(["9.9.9.9"], new DomainsOptions { Resolvers = ["9.9.9.9"] }.EffectiveResolvers);
    }
}
