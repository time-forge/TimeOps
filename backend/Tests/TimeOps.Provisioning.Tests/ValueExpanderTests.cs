using TimeOps.Provisioning.Modules;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class ValueExpanderTests
{
    private static string Expand(string text, params (string Name, string Value)[] env) =>
        ValueExpander.Expand(text, env.ToDictionary(e => e.Name, e => e.Value, StringComparer.Ordinal));

    [Fact]
    public void Expand_PlainReference_IsReplaced() =>
        Assert.Equal("1-x", Expand("$TIMEOPS_INPUT_A-x", ("TIMEOPS_INPUT_A", "1")));

    [Fact]
    public void Expand_BracedReference_IsReplaced() =>
        Assert.Equal("a1b", Expand("a${TIMEOPS_INPUT_A}b", ("TIMEOPS_INPUT_A", "1")));

    [Fact]
    public void Expand_MissingWithFallbackReference_UsesFallback() =>
        Assert.Equal("2222", Expand("${TIMEOPS_INPUT_P:-$TIMEOPS_SSH_PORT}", ("TIMEOPS_SSH_PORT", "2222")));

    [Fact]
    public void Expand_PresentWithFallback_UsesValue() =>
        Assert.Equal("22", Expand("${TIMEOPS_INPUT_P:-$TIMEOPS_SSH_PORT}", ("TIMEOPS_INPUT_P", "22"), ("TIMEOPS_SSH_PORT", "2222")));

    [Fact]
    public void Expand_OtherVariables_StayLiteral() =>
        Assert.Equal("$HOME $$ ${PATH} $(id)", Expand("$HOME $$ ${PATH} $(id)"));

    [Fact]
    public void Expand_EscapedReference_IsLiteral() =>
        Assert.Equal("$TIMEOPS_X", Expand("$$TIMEOPS_X", ("TIMEOPS_X", "no")));

    [Fact]
    public void Expand_UnknownTimeOpsName_IsEmpty() =>
        Assert.Equal("[]", Expand("[$TIMEOPS_NOPE]"));
}
