using TimeOps.Application.Features.Variables;
using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Variables;

public sealed class VariableReferencesTests
{
    private static readonly Guid Dev = Guid.NewGuid();
    private static readonly Guid Prod = Guid.NewGuid();

    private static Dictionary<string, AppliedVariable> Values(params (string Name, Guid Group, string Value)[] values) =>
        values.ToDictionary(v => v.Name, v => new AppliedVariable(v.Group, v.Value));

    private static bool Changed(string[] refs, Dictionary<string, AppliedVariable> applied, Dictionary<string, AppliedVariable> current) =>
        VariableReferences.Changed(refs, true, VariableValues.Write(applied), current);

    [Fact]
    public void Changed_NeverApplied_IsFalse() =>
        Assert.False(VariableReferences.Changed(["URL"], false, null, Values(("URL", Dev, "a"))));

    [Fact]
    public void Changed_SameValueAndGroup_IsFalse() => Assert.False(Changed(["URL"], Values(("URL", Dev, "a")), Values(("URL", Dev, "a"))));

    [Fact]
    public void Changed_OtherValueOrGroup_IsTrue()
    {
        Assert.True(Changed(["URL"], Values(("URL", Dev, "a")), Values(("URL", Dev, "b"))));
        Assert.True(Changed(["URL"], Values(("URL", Dev, "a")), Values(("URL", Prod, "a"))));
    }

    [Fact]
    public void Changed_ReferenceAddedRemovedOrGone_IsTrue()
    {
        Assert.True(Changed(["URL"], Values(), Values(("URL", Dev, "a"))));
        Assert.True(Changed([], Values(("URL", Dev, "a")), Values()));
        Assert.True(Changed(["URL"], Values(("URL", Dev, "a")), Values()));
    }

    [Fact]
    public void Changed_AppliedBeforeVariables_WithoutReferences_IsFalse() => Assert.False(VariableReferences.Changed([], true, null, Values()));

    [Fact]
    public void Collect_YamlAndValues_VariablesOnly()
    {
        const string yaml = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }\ndata: { u: \"${{ vars.URL }}\" }";
        const string values = "a: ${{ vars.LEVEL }}\nb: ${{ secrets.DB }}";

        Assert.Equal(["LEVEL", "URL"], VariableReferences.Collect(AppSourceType.Yaml, yaml, values));
        Assert.Equal(["LEVEL"], VariableReferences.Collect(AppSourceType.HelmRepo, null, values));
        Assert.Empty(VariableReferences.Collect(AppSourceType.HelmRepo, null, null));
    }
}
