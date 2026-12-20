using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Docker.Tests;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ComposeEnvFileTests
{
    [Fact]
    public void Format_DoubleQuotesAndEscapes_InNameOrder()
    {
        var text = ComposeEnvFile.Format(new Dictionary<string, string>
        {
            ["TIMEOPS_SECRET_B"] = "a\"b\\c$d\ne",
            ["TIMEOPS_SECRET_A"] = "plain",
        });

        Assert.Equal("TIMEOPS_SECRET_A=\"plain\"\nTIMEOPS_SECRET_B=\"a\\\"b\\\\c$$d\\ne\"\n", text);
    }

    [Fact]
    public void Format_RefusesACarriageReturn()
    {
        Assert.False(ComposeEnvFile.CanHold("a\r\nb"));
        Assert.Throws<ArgumentException>(() => ComposeEnvFile.Format(new Dictionary<string, string> { ["X"] = "a\r\nb" }));
    }

    [Fact]
    public void Variable_PrefixesTheSecretName() => Assert.Equal("TIMEOPS_SECRET_DB_PASSWORD", ComposeEnvFile.Variable("DB_PASSWORD"));

    [Fact]
    public void WorkspaceVariable_HasItsOwnPrefix() => Assert.Equal("TIMEOPS_VAR_API_URL", ComposeEnvFile.WorkspaceVariable("API_URL"));
}
