using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using TimeOps.Security.Tests;
using YamlDotNet.RepresentationModel;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>`${{ vars.NAME }}` next to `${{ secrets.NAME }}` (spec 2026-12-20-workspace-variables-design).</summary>
public sealed class VariablePlaceholdersTests
{
    private const string Url = "https://api.example.com";
    private const string SecretReference = "${{ secrets.SAME }}";

    private static readonly Dictionary<string, string> Secrets = new(StringComparer.Ordinal) { ["SAME"] = "from-secret" };

    private static readonly Dictionary<string, string> Vars = new(StringComparer.Ordinal)
    {
        ["API_URL"] = Url,
        ["SAME"] = "from-var",
        ["SNEAKY"] = SecretReference,
    };

    private static string ConfigMap(string value) => $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: cfg }}\ndata:\n  KEY: \"{value}\"";

    private static string Secret(string value) => $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: db }}\nstringData:\n  KEY: \"{value}\"";

    private static string? Substituted(string yaml, string field) =>
        (string?)SecretPlaceholders.SubstituteManifests(ManifestParser.Parse(yaml), Secrets, Vars).Single().Body[field]!["KEY"];

    [Fact]
    public void ScanValues_SeparatesKinds()
    {
        var scan = SecretPlaceholders.ScanValues("a: ${{ vars.API_URL }}\nb: ${{ secrets.DB }}");

        Assert.Equal(["API_URL"], scan.Variables);
        Assert.Equal(["DB"], scan.Names);
        Assert.Empty(scan.Issues);
    }

    /// <summary>A Secret's <c>data</c> is base64: the reference as plain text would reach the cluster unreplaced.</summary>
    [Fact]
    public void PlainReferenceInSecretData_IsRefused_OnSaveAndInTheRender()
    {
        var manifests = ManifestParser.Parse(Secret("${{ vars.API_URL }}").Replace("stringData", "data", StringComparison.Ordinal));

        Assert.Contains("stringData", Assert.Single(SecretPlaceholders.ScanManifests(manifests).Issues).Message, StringComparison.Ordinal);
        Assert.Contains("data.KEY", Assert.Single(SecretPlaceholders.ScanRendered(manifests).MisplacedVariables).Path, StringComparison.Ordinal);
    }

    [Fact]
    public void EncodedReferenceInSecretData_IsReplaced()
    {
        var encoded = Convert.ToBase64String("x-${{ vars.API_URL }}"u8.ToArray());
        var manifests = ManifestParser.Parse(Secret(encoded).Replace("stringData", "data", StringComparison.Ordinal));

        Assert.Empty(SecretPlaceholders.ScanRendered(manifests).MisplacedVariables);
        Assert.Equal("x-" + Url, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(
            (string)SecretPlaceholders.SubstituteManifests(manifests, Secrets, Vars).Single().Body["data"]!["KEY"]!)));
    }

    [Fact]
    public void ScanValues_VariableInKey_IsRefused() =>
        Assert.Single(SecretPlaceholders.ScanValues("${{ vars.API_URL }}: x").Issues);

    [Theory]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg }\ndata: { U: \"${{ vars.API_URL }}\" }")]
    [InlineData("apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { U: \"${{ vars.API_URL }}\" }")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, annotations: { a: \"${{ vars.API_URL }}\" } }")]
    [InlineData("apiVersion: v1\nkind: Pod\nmetadata: { name: p }\nspec: { containers: [ { name: c, env: [ { name: U, value: \"${{ vars.API_URL }}\" } ], args: [\"${{ vars.API_URL }}\"] } ] }")]
    public void ScanManifests_VariableAnywhereInAValue_IsAllowed(string yaml)
    {
        var scan = SecretPlaceholders.ScanManifests(ManifestParser.Parse(yaml));
        var rendered = SecretPlaceholders.ScanRendered(ManifestParser.Parse(yaml));

        Assert.Equal(["API_URL"], scan.Variables);
        Assert.Empty(scan.Names);
        Assert.Empty(scan.Issues);
        Assert.Equal(["API_URL"], rendered.Variables);
        Assert.Empty(rendered.MisplacedVariables);
    }

    /// <summary>The identity of an object is read before substitution, and group scopes are checked against the namespace.</summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg }\ndata: { \"${{ vars.API_URL }}\": x }")]
    [InlineData("apiVersion: \"${{ vars.API_URL }}\"\nkind: ConfigMap\nmetadata: { name: cfg }")]
    [InlineData("apiVersion: v1\nkind: \"${{ vars.API_URL }}\"\nmetadata: { name: cfg }")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: \"x-${{ vars.API_URL }}\" }")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, namespace: \"${{ vars.API_URL }}\" }")]
    public void VariableInKeyOrIdentity_IsRefusedOnSaveAndInTheRender(string yaml)
    {
        Assert.Single(SecretPlaceholders.ScanManifests(ManifestParser.Parse(yaml)).Issues);

        var rendered = SecretPlaceholders.ScanRendered(ManifestParser.Parse(yaml));
        Assert.Single(rendered.MisplacedVariables);
        Assert.Empty(rendered.Misplaced);
        Assert.Empty(rendered.Variables);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void SecretNextToAVariableInAConfigMap_StillRefused()
    {
        var manifests = ManifestParser.Parse(ConfigMap("${{ vars.API_URL }}${{ secrets.SAME }}"));

        Assert.Single(SecretPlaceholders.ScanManifests(manifests).Issues);
        Assert.Single(SecretPlaceholders.ScanRendered(manifests).Misplaced);
        Assert.DoesNotContain("from-secret", SecretPlaceholders.SubstituteManifests(manifests, Secrets, Vars).Single().Body.ToJsonString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Substitute_SameNameInBothKinds_EachGetsItsOwn()
    {
        Assert.Equal("from-var/from-secret", Substituted(Secret("${{ vars.SAME }}/${{ secrets.SAME }}"), "stringData"));
        Assert.Contains("from-var/from-secret",
            SecretPlaceholders.SubstituteValues("a: ${{ vars.SAME }}/${{ secrets.SAME }}", Secrets, variables: Vars), StringComparison.Ordinal);
    }

    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData(true)]
    [InlineData(false)]
    public void Substitute_VariableHoldingASecretReference_StaysText(bool throughHelm)
    {
        foreach (var (yaml, field) in new[] { (ConfigMap("${{ vars.SNEAKY }}"), "data"), (Secret("${{ vars.SNEAKY }}"), "stringData") })
        {
            // Helm values first (escapes kept), then the pass over what the chart rendered from them.
            var source = throughHelm ? SecretPlaceholders.SubstituteValues(yaml, Secrets, keepEscaped: true, Vars) : yaml;

            Assert.Equal(SecretReference, Substituted(source, field));
        }
    }

    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("a: \"b\" # c\n d: e\n")]
    [InlineData("{{ .Values.x }}")]
    [InlineData("$HOME `id` $(id)")]
    [InlineData("- x\n- y")]
    [InlineData("true")]
    public void Substitute_HostileValue_StaysOneStringScalar(string value)
    {
        var yaml = SecretPlaceholders.SubstituteValues("k: ${{ vars.X }}", Secrets, variables: new Dictionary<string, string> { ["X"] = value });

        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        var root = (YamlMappingNode)stream.Documents.Single().RootNode;
        var scalar = Assert.IsType<YamlScalarNode>(Assert.Single(root.Children).Value);
        Assert.Equal(value, scalar.Value);
        Assert.Equal(YamlDotNet.Core.ScalarStyle.DoubleQuoted, scalar.Style);
    }

    [Fact]
    public void SubstituteManifests_Base64SecretData_VariableReplacedAndReEncoded()
    {
        static string Encode(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));
        var yaml = $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: db }}\ndata:\n  KEY: {Encode("u=${{ vars.API_URL }}")}";

        Assert.Equal(["API_URL"], SecretPlaceholders.ScanRendered(ManifestParser.Parse(yaml)).Variables);
        Assert.Equal(Encode("u=" + Url), Substituted(yaml, "data"));
    }

    [Fact]
    public void SubstituteManifests_VariableNextToMalformed_KeepsMalformed() =>
        Assert.Equal(Url + " ${{ github.sha }}", Substituted(ConfigMap("${{ vars.API_URL }} ${{ github.sha }}"), "data"));

    [Fact]
    public void Substitute_UnavailableVariable_Throws_EvenWhenASecretHasTheName()
    {
        var secrets = new Dictionary<string, string> { ["DB"] = "from-secret" };

        Assert.Throws<SecretPlaceholderException>(() => SecretPlaceholders.SubstituteValues("a: ${{ vars.DB }}", secrets));
        Assert.Throws<SecretPlaceholderException>(() =>
            SecretPlaceholders.SubstituteManifests(ManifestParser.Parse(ConfigMap("${{ vars.DB }}")), secrets, Vars));
    }

    [Theory]
    [InlineData("${{ vars.api-url }}")]
    [InlineData("${{ var.API_URL }}")]
    [InlineData("${{ Vars.API_URL }}")]
    public void Malformed_SuggestsTheVariable(string written)
    {
        var inValues = Assert.Single(SecretPlaceholders.ScanValues($"a: \"{written}\"").Issues);
        var inConfigMap = Assert.Single(SecretPlaceholders.ScanManifests(ManifestParser.Parse(ConfigMap(written))).Issues);

        Assert.Contains("${{ vars.API_URL }}", inValues.Message, StringComparison.Ordinal);
        Assert.Contains("${{ vars.API_URL }}", inConfigMap.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Escape_KeepsLiteral()
    {
        Assert.Empty(SecretPlaceholders.ScanValues("a: $${{ vars.API_URL }}").Variables);
        Assert.Equal("${{ vars.API_URL }}", Substituted(ConfigMap("$${{ vars.API_URL }}"), "data"));
    }
}
