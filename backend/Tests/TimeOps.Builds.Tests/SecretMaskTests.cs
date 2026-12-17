using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Builds.Tests;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SecretMaskTests
{
    [Fact]
    public void Apply_WithSeveralValues_ReplacesEveryOne()
    {
        var mask = new SecretMask(["s3cret-token", "hunter22"]);

        Assert.Equal("#5 token=*** pw=*** again ***", mask.Apply("#5 token=s3cret-token pw=hunter22 again s3cret-token"));
    }

    [Fact]
    public void Apply_MultiLineValue_MasksEachLine()
    {
        var mask = new SecretMask(["-----BEGIN KEY-----\nAAAABBBBCCCC\n-----END KEY-----"]);

        Assert.Equal("#7 ***", mask.Apply("#7 AAAABBBBCCCC"));
    }

    [Fact]
    public void Apply_ShortValues_AreNotMasked()
    {
        var mask = new SecretMask(["abc", ""]);

        Assert.Equal("abc def", mask.Apply("abc def"));
    }

    [Fact]
    public void Apply_ValueContainingAnother_MasksTheLongerFirst()
    {
        var mask = new SecretMask(["pass", "password123"]);

        Assert.Equal("x=***", mask.Apply("x=password123"));
    }
}
