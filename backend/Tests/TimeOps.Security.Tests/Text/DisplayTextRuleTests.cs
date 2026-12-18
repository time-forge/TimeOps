using TimeOps.Security.Text;
using Xunit;

namespace TimeOps.Security.Tests.Text;

/// <summary>The library's display-text rule, by code point (the Api's validators reach it through DisplayText).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class DisplayTextRuleTests
{
    [Theory]
    [InlineData("a\u202Eb")]       // override
    [InlineData("a\u200Fb")]       // right-to-left mark
    [InlineData("a\uFEFFb")]       // BOM
    [InlineData("a\U000E0041b")]   // tag character (surrogate pair)
    [InlineData("a\U000F0000b")]   // private use (surrogate pair)
    [InlineData("a\u0378b")]       // unassigned
    [InlineData("a\0b")]
    public void Refused(string text)
    {
        Assert.False(DisplayTextRule.IsSafeName(text));
        Assert.False(DisplayTextRule.IsSafeDescription(text));
    }

    [Theory]
    [InlineData("Máy chủ Hà Nội")]
    [InlineData("👩\u200D💻")]
    [InlineData("🚀")]
    public void Kept(string text)
    {
        Assert.True(DisplayTextRule.IsSafeName(text));
        Assert.True(DisplayTextRule.IsSafeDescription(text));
    }

    [Fact]
    public void LoneSurrogate_IsRefused() => Assert.False(DisplayTextRule.IsSafeName("a" + (char)0xD800));

    [Fact]
    public void LineBreak_OnlyInADescription()
    {
        Assert.False(DisplayTextRule.IsSafeName("a\nb"));
        Assert.True(DisplayTextRule.IsSafeDescription("a\nb\tc\r\n"));
    }
}
