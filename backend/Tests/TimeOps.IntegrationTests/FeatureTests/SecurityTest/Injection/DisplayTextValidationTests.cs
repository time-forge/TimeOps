using TimeOps.Application.Common;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Injection;

/// <summary>docs/security.md SEC-54: the one rule for names and descriptions people type (<see cref="DisplayTextValidationExtensions"/>).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class DisplayTextValidationTests
{
    [Theory]
    [InlineData("\u202A")] [InlineData("\u202B")] [InlineData("\u202C")] [InlineData("\u202D")] [InlineData("\u202E")] // embeddings, overrides
    [InlineData("\u2066")] [InlineData("\u2067")] [InlineData("\u2068")] [InlineData("\u2069")]                        // isolates
    [InlineData("\0")] [InlineData("\u001B")] [InlineData("\u007F")] [InlineData("\u0085")] [InlineData("\u009F")]   // C0, DEL, C1
    [InlineData("\u200B")] [InlineData("\u2060")] [InlineData("\uFEFF")] [InlineData("\u00AD")]                        // invisible: zero-width space, word joiner, BOM, soft hyphen
    [InlineData("\u200E")] [InlineData("\u200F")] [InlineData("\u061C")]                                              // direction marks (reorder digits and punctuation)
    [InlineData("\u2028")] [InlineData("\u2029")]                                                                     // line and paragraph separators
    [InlineData("\U000E0041")] [InlineData("\U000E007F")]                                                              // tag characters: hidden text for AI agents (outside the BMP)
    [InlineData("\uE000")] [InlineData("\U000F0000")]                                                                 // private use
    public void Name_AndDescription_RefuseControlAndBidiCharacters(string character)
    {
        Assert.False(DisplayTextValidationExtensions.IsSafeName($"a{character}b"));
        Assert.False(DisplayTextValidationExtensions.IsSafeDescription($"a{character}b"));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\t")]
    public void LineBreakOrTab_IsRefusedInAName_KeptInADescription(string character)
    {
        Assert.False(DisplayTextValidationExtensions.IsSafeName($"a{character}b"));
        Assert.True(DisplayTextValidationExtensions.IsSafeDescription($"first{character}second"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Máy chủ Hà Nội")]
    [InlineData("خادم الإنتاج")]
    [InlineData("שרת ראשי")]
    [InlineData("👩\u200D💻 team")]          // U+200D zero-width joiner
    [InlineData("🚀 \U0001F680")]       // characters outside the BMP (surrogate pairs) that are visible
    [InlineData("👍🏽 ❤\uFE0F")]              // skin tone modifier, variation selector
    [InlineData("<img src=x onerror=alert(1)>")] // markup is text: React escapes it
    public void HonestText_IsKept(string text)
    {
        Assert.True(DisplayTextValidationExtensions.IsSafeName(text));
        Assert.True(DisplayTextValidationExtensions.IsSafeDescription(text));
    }

    /// <summary>Built at run time: an attribute stores strings as UTF-8, which turns a lone surrogate into U+FFFD.</summary>
    [Theory]
    [InlineData(0xD800)]
    [InlineData(0xDBFF)]
    [InlineData(0xDC00)]
    public void LoneSurrogate_IsRefused(int unit)
    {
        var text = "a" + (char)unit + "b";

        Assert.False(DisplayTextValidationExtensions.IsSafeName(text));
        Assert.False(DisplayTextValidationExtensions.IsSafeDescription(text));
    }

    [Fact]
    public void Null_IsLeftToTheRequiredRule() =>
        Assert.True(DisplayTextValidationExtensions.IsSafeName(null) && DisplayTextValidationExtensions.IsSafeDescription(null));
}
