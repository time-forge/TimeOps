using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Rendering;
using TimeOps.Kubernetes.Secrets;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>SEC-57: every YAML reader of the engine goes through <see cref="YamlLimits"/>.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ParsingLimitsTests
{
    private const int TooDeep = YamlLimits.MaxDepth + 50;
    private const int BombLevels = 5;
    private const string ConfigMap = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: x }\ndata:\n";
    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal) { ["A"] = "v" };

    public static TheoryData<string> Hostile() => new()
    {
        ConfigMap + "  deep: " + YamlAttacks.FlowNesting(TooDeep),
        ConfigMap + Indent(YamlAttacks.AliasBomb(BombLevels)),
        ConfigMap + "  self: &a [ *a ]\n",
        ConfigMap + Indent(YamlAttacks.AliasBombTopDown(BombLevels)),
    };

    public static TheoryData<string> HostileWithReference() => new()
    {
        "deep: " + YamlAttacks.FlowNesting(TooDeep).Replace("[]", "[\"${{ secrets.A }}\"]", StringComparison.Ordinal),
        YamlAttacks.AliasBomb(BombLevels, "${{ secrets.A }}"),
        "a: &a [ \"${{ secrets.A }}\", *a ]\n",
        YamlAttacks.AliasBombTopDown(BombLevels, "${{ secrets.A }}"),
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void ManifestParser_DeepOrAliasBomb_IsInvalidYaml(string yaml)
    {
        var error = Assert.Throws<ManifestFormatException>(() => ManifestParser.Parse(yaml));

        Assert.StartsWith("invalid YAML", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(HostileWithReference))]
    public void HelmValues_DeepOrAliasBomb_IsInvalidYaml(string yaml)
    {
        Assert.StartsWith("Values are not valid YAML", HelmValues.Validate(yaml), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(HostileWithReference))]
    public void ScanValues_DeepOrAliasBomb_IsNotWalked(string yaml)
    {
        // The values validator reports the YAML error; the scan does not walk the document.
        var (names, issues) = SecretPlaceholders.ScanValues(yaml);

        Assert.Empty(names);
        Assert.Empty(issues);
    }

    [Theory]
    [MemberData(nameof(HostileWithReference))]
    public void SubstituteValues_DeepOrAliasBomb_Throws(string yaml)
    {
        Assert.Throws<YamlLimitException>(() => SecretPlaceholders.SubstituteValues(yaml, Values));
    }

    [Theory]
    [InlineData(2_000)]
    [InlineData(30_000)]
    public void Kubeconfig_NestedTooDeep_IsNotAKubeconfig(int depth)
    {
        // A pasted kubeconfig, or k3s.yaml read from a server: typed reading recurses too.
        var yaml = "apiVersion: v1\nkind: Config\nextensions:\n  - name: e\n    extension: " + YamlAttacks.FlowNesting(depth);

        Assert.Throws<Connection.KubeconfigInvalidException>(() => Connection.KubeconfigInspector.Inspect(yaml, null));
    }

    private static string Indent(string yaml) =>
        string.Concat(yaml.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => "  " + line + "\n"));
}
