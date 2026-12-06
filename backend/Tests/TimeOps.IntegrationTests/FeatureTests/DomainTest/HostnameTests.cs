using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DomainTest;

public sealed class HostnameTests
{
    [Theory]
    [InlineData("Shop.Example.COM.", "shop.example.com")]
    [InlineData("  www.example.com ", "www.example.com")]
    [InlineData("bücher.de", "xn--bcher-kva.de")]
    [InlineData("a-b.c-d.example", "a-b.c-d.example")]
    public void TryParse_ValidInput_Normalizes(string input, string expected)
    {
        Assert.True(Hostname.TryParse(input, out var host, out var problem));
        Assert.Null(problem);
        Assert.Equal(expected, host.Value);
    }

    [Theory]
    [InlineData("", Hostname.EmptyProblem)]
    [InlineData("https://a.com", Hostname.SchemeProblem)]
    [InlineData("a.com:80", Hostname.SchemeProblem)]
    [InlineData("a.com/x", Hostname.SchemeProblem)]
    [InlineData("a.com?x=1", Hostname.SchemeProblem)]
    [InlineData("*.a.com", Hostname.WildcardProblem)]
    [InlineData("1.2.3.4", Hostname.AddressProblem)]
    [InlineData("::1", Hostname.AddressProblem)]
    [InlineData("localhost", Hostname.SingleLabelProblem)]
    [InlineData("intranet", Hostname.SingleLabelProblem)]
    [InlineData("-a.com", Hostname.LabelProblem)]
    [InlineData("a_b.com", Hostname.LabelProblem)]
    [InlineData("a..com", Hostname.LabelProblem)]
    [InlineData("shop.example.123", Hostname.AddressProblem)]
    public void TryParse_InvalidInput_Refused(string input, string expected)
    {
        Assert.False(Hostname.TryParse(input, out _, out var problem));
        Assert.Equal(expected, problem);
    }

    [Fact]
    public void TryParse_LongLabelOrName_Refused()
    {
        Assert.False(Hostname.TryParse(new string('a', 64) + ".com", out _, out _));
        Assert.False(Hostname.TryParse(string.Join('.', Enumerable.Repeat(new string('a', 60), 5)), out _, out var problem));
        Assert.Equal(Hostname.TooLongProblem, problem);
    }

    [Fact]
    public void IsSslip_DetectsGeneratedNames()
    {
        Assert.True(Hostname.Parse("shop-abc123.1-2-3-4.sslip.io").IsSslip);
        Assert.False(Hostname.Parse("shop.example.com").IsSslip);
    }
}
