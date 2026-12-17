using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using TimeOps.Security.Tests;
using YamlDotNet.RepresentationModel;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class SecretPlaceholdersTests
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
    {
        ["DB_PASSWORD"] = "s3cr3t",
        ["TRICKY"] = "a: \"b\" # c\n d\n",
        ["LEADING"] = " lead",
    };

    [Theory]
    [InlineData(" db-password ", "DB_PASSWORD")]
    [InlineData("db  pass", "DB_PASS")]
    [InlineData("a.b-c", "A_B_C")]
    [InlineData("DB__X", "DB_X")]
    [InlineData("Already_OK", "ALREADY_OK")]
    [InlineData("1KEY", null)]
    [InlineData("mật", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("-x", null)]
    public void Normalize_Table(string input, string? expected) => Assert.Equal(expected, SecretNames.Normalize(input));

    [Fact]
    public void Normalize_101Chars_IsNull()
    {
        Assert.NotNull(SecretNames.Normalize("A" + new string('B', 99)));
        Assert.Null(SecretNames.Normalize("A" + new string('B', 100)));
    }

    [Fact]
    public void Scan_WhitespaceInsideBraces_IsOneName()
    {
        var (names, issues) = SecretPlaceholders.ScanValues("a: ${{secrets.DB_PASSWORD}}\nb: '${{   secrets.DB_PASSWORD   }}'\nc: x");

        Assert.Equal(["DB_PASSWORD"], names);
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("${{ DB_PASSWORD }}", "${{ secrets.DB_PASSWORD }}")]
    [InlineData("${{ secret.DB_PASSWORD }}", "${{ secrets.DB_PASSWORD }}")]
    [InlineData("${{ secrets.db-password }}", "${{ secrets.DB_PASSWORD }}")]
    [InlineData("${{ Secrets.DB_PASSWORD }}", "${{ secrets.DB_PASSWORD }}")]
    public void Scan_WrongSpellings_AreIssuesWithSuggestion(string placeholder, string suggestion)
    {
        var (names, issues) = SecretPlaceholders.ScanValues($"auth:\n  password: \"{placeholder}\"");

        Assert.Empty(names);
        var issue = Assert.Single(issues);
        Assert.Equal("auth.password", issue.Path);
        Assert.Contains(suggestion, issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scan_Unclosed_IsIssue() =>
        Assert.Single(SecretPlaceholders.ScanValues("a: \"${{ secrets.X\"").Issues);

    [Fact]
    public void Scan_KeyPlaceholder_IsIssue()
    {
        var issue = Assert.Single(SecretPlaceholders.ScanValues("\"${{ secrets.DB_PASSWORD }}\": 1").Issues);

        Assert.Contains("key", issue.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scan_EscapedDollar_IsLiteral()
    {
        var (names, issues) = SecretPlaceholders.ScanValues("a: \"$${{ secrets.NOPE }}\"");

        Assert.Empty(names);
        Assert.Empty(issues);
    }

    [Fact]
    public void Scan_NestedListsAndMaps_Found()
    {
        var (names, _) = SecretPlaceholders.ScanValues("x:\n  - y: ${{ secrets.A_B }}\n  - ${{ secrets.C }}");

        Assert.Equal(["A_B", "C"], names.Order());
    }

    private static IReadOnlyList<Manifest> Parse(string yaml) => ManifestParser.Parse(yaml);

    [Fact]
    public void ScanManifests_SecretStringData_IsAllowed()
    {
        var (names, issues) = SecretPlaceholders.ScanManifests(Parse("""
            apiVersion: v1
            kind: Secret
            metadata: { name: db }
            stringData:
              URL: "postgres://app:${{ secrets.DB_PASSWORD }}@db/app"
            """));

        Assert.Equal(["DB_PASSWORD"], names);
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("""
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { template: { spec: { containers: [ { name: web, image: nginx, env: [ { name: P, value: "${{ secrets.DB_PASSWORD }}" } ] } ] } } }
        """, "Deployment/web")]
    [InlineData("""
        apiVersion: v1
        kind: ConfigMap
        metadata: { name: cfg }
        data: { p: "${{ secrets.DB_PASSWORD }}" }
        """, "ConfigMap/cfg")]
    [InlineData("""
        apiVersion: v1
        kind: Secret
        metadata: { name: db, annotations: { a: "${{ secrets.DB_PASSWORD }}" } }
        """, "Secret/db")]
    [InlineData("""
        apiVersion: v1
        kind: Secret
        metadata: { name: db }
        data: { p: "${{ secrets.DB_PASSWORD }}" }
        """, "Secret/db")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ScanManifests_OutsideSecretStringData_IsIssue(string yaml, string objectName)
    {
        var issue = Assert.Single(SecretPlaceholders.ScanManifests(Parse(yaml)).Issues);

        Assert.StartsWith(objectName, issue.Path, StringComparison.Ordinal);
        Assert.Contains("stringData", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Substitute_ValueWithYamlMetacharacters_StaysOneString()
    {
        const string values = "auth:\n  password: ${{ secrets.TRICKY }}\n  other: ${{ secrets.LEADING }}\nreplicas: 2\n";

        var result = SecretPlaceholders.SubstituteValues(values, Values);

        var root = Load(result);
        var auth = (YamlMappingNode)root["auth"];
        Assert.Equal(Values["TRICKY"], ((YamlScalarNode)auth["password"]).Value);
        Assert.Equal(Values["LEADING"], ((YamlScalarNode)auth["other"]).Value);
        Assert.Equal(2, auth.Children.Count);
        Assert.Equal("2", ((YamlScalarNode)root["replicas"]).Value);
        Assert.Equal(2, root.Children.Count);
    }

    [Fact]
    public void Substitute_Embedded_InUrl()
    {
        var result = SecretPlaceholders.SubstituteValues("url: \"postgres://app:${{ secrets.DB_PASSWORD }}@db/app\"", Values);

        Assert.Equal("postgres://app:s3cr3t@db/app", ((YamlScalarNode)Load(result)["url"]).Value);
    }

    [Fact]
    public void Substitute_NumericLookingValue_StaysString()
    {
        var result = SecretPlaceholders.SubstituteValues("p: ${{ secrets.N }}", new Dictionary<string, string> { ["N"] = "0123" });

        var scalar = (YamlScalarNode)Load(result)["p"];
        Assert.Equal("0123", scalar.Value);
        Assert.NotEqual(YamlDotNet.Core.ScalarStyle.Plain, scalar.Style);
    }

    [Fact]
    public void Substitute_Escape_LeavesLiteral()
    {
        var result = SecretPlaceholders.SubstituteValues("a: \"$${{ secrets.X }}\"", Values);

        Assert.Equal("${{ secrets.X }}", ((YamlScalarNode)Load(result)["a"]).Value);
    }

    [Fact]
    public void Substitute_MalformedReference_StaysLiteral()
    {
        var result = SecretPlaceholders.SubstituteValues("cmd: echo ${{ github.sha }} ${{ secrets.DB_PASSWORD }}", Values);

        Assert.Contains("echo ${{ github.sha }} ", result, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.DB_PASSWORD", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Substitute_ReferenceOutsideStringData_StaysLiteral_NotSubstituted()
    {
        var manifests = ManifestParser.Parse("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }\ndata: { run: \"${{ secrets.DB_PASSWORD }}\", ci: \"${{ github.sha }}\" }");

        var result = SecretPlaceholders.SubstituteManifests(manifests, Values).Single();

        Assert.Equal("${{ secrets.DB_PASSWORD }}", (string?)result.Body["data"]!["run"]);
        Assert.Equal("${{ github.sha }}", (string?)result.Body["data"]!["ci"]);
    }

    [Fact]
    public void Substitute_ReferenceInKey_StaysLiteral()
    {
        var result = SecretPlaceholders.SubstituteValues("\"${{ secrets.DB_PASSWORD }}\": 1", Values);

        Assert.Contains("${{ secrets.DB_PASSWORD }}", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Substitute_UnknownName_Throws() =>
        Assert.Throws<SecretPlaceholderException>(() => SecretPlaceholders.SubstituteValues("a: ${{ secrets.MISSING }}", Values));

    [Fact]
    public void Substitute_NoPlaceholders_ReturnsInputUnchanged()
    {
        const string values = "# comment\na: 1   \n";

        Assert.Equal(values, SecretPlaceholders.SubstituteValues(values, Values));
    }

    [Fact]
    public void SubstituteManifests_SecretStringData_Replaced_OthersUntouched()
    {
        var manifests = Parse("""
            apiVersion: v1
            kind: Secret
            metadata: { name: db }
            stringData: { P: "${{ secrets.TRICKY }}", URL: "x:${{ secrets.DB_PASSWORD }}" }
            ---
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: cfg }
            data: { note: "$${{ secrets.X }}" }
            """);

        var result = SecretPlaceholders.SubstituteManifests(manifests, Values);

        Assert.Equal(Values["TRICKY"], (string?)result[0].Body["stringData"]!["P"]);
        Assert.Equal("x:s3cr3t", (string?)result[0].Body["stringData"]!["URL"]);
        Assert.Equal("${{ secrets.X }}", (string?)result[1].Body["data"]!["note"]);
        Assert.Equal("${{ secrets.TRICKY }}", (string?)manifests[0].Body["stringData"]!["P"]); // input not mutated
    }

    private static string B64(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));

    private static string Unb64(string? base64) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64!));

    /// <summary>What a chart's templates render: stringData, b64enc data, binary data, and a ConfigMap.</summary>
    private static IReadOnlyList<Manifest> Rendered(string configValue) => Parse($$$"""
        apiVersion: v1
        kind: Secret
        metadata: { name: db }
        stringData: { P: "${{ secrets.DB_PASSWORD }}" }
        data: { URL: "{{{B64("x:${{ secrets.TRICKY }}")}}}", BIN: "{{{Convert.ToBase64String([0xff, 0xfe, 0x00])}}}", PLAIN: "{{{B64("plain")}}}" }
        ---
        apiVersion: v1
        kind: ConfigMap
        metadata: { name: cfg }
        data: { v: "{{{configValue}}}" }
        """);

    [Fact]
    public void ScanRendered_SecretStringDataAndBase64Data_AreNames()
    {
        var (names, misplaced) = SecretPlaceholders.ScanRendered(Rendered("ci ${{ github.sha }} $${{ secrets.X }}"));

        Assert.Equal(["DB_PASSWORD", "TRICKY"], names);
        Assert.Empty(misplaced); // malformed and escaped references are not references
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ScanRendered_ReferenceOutsideSecret_IsMisplaced()
    {
        var (_, misplaced) = SecretPlaceholders.ScanRendered(Rendered("${{ secrets.LEADING }}"));

        Assert.StartsWith("ConfigMap/cfg", Assert.Single(misplaced).Path, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("apiVersion: v1\nkind: Secret\nmetadata: { name: s, annotations: { a: \"${{ secrets.X }}\" } }", "Secret/s metadata.annotations.a")]
    [InlineData("apiVersion: v1\nkind: Secret\nmetadata: { name: s }\nstringData: { \"${{ secrets.X }}\": v }", "Secret/s stringData.${{ secrets.X }}")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }\ndata: { \"k-${{ secrets.X }}\": v }", "ConfigMap/c data.k-${{ secrets.X }}")]
    public void ScanRendered_ReferenceInSecretMetadataOrAnyKey_IsMisplaced(string yaml, string path)
    {
        var (names, misplaced) = SecretPlaceholders.ScanRendered(Parse(yaml));

        Assert.Empty(names);
        Assert.Equal(path, Assert.Single(misplaced).Path);
    }

    [Fact]
    public void ScanRendered_MalformedKey_IsIgnored() =>
        Assert.Empty(SecretPlaceholders.ScanRendered(Parse("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }\ndata: { \"${{ github.sha }}\": v }")).Misplaced);

    [Fact]
    public void SubstituteManifests_Base64Data_ReplacedAndReEncoded_BinaryUntouched()
    {
        var manifests = Rendered("$${{ secrets.X }}");

        var result = SecretPlaceholders.SubstituteManifests(manifests, Values);

        var data = result[0].Body["data"]!;
        Assert.Equal("x:" + Values["TRICKY"], Unb64((string?)data["URL"]));
        Assert.Equal((string?)manifests[0].Body["data"]!["BIN"], (string?)data["BIN"]);
        Assert.Equal((string?)manifests[0].Body["data"]!["PLAIN"], (string?)data["PLAIN"]);
        Assert.Equal("s3cr3t", (string?)result[0].Body["stringData"]!["P"]);
        Assert.Equal("${{ secrets.X }}", (string?)result[1].Body["data"]!["v"]);
    }

    [Fact]
    public void SubstituteValues_KeepEscaped_EscapesEveryOpening()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["A"] = "v-${{ secrets.B }}" };

        var result = SecretPlaceholders.SubstituteValues("a: ${{ secrets.A }}\nb: $${{ secrets.B }}\nc: ${{ github.sha }}", values, keepEscaped: true);

        var root = Load(result);
        Assert.Equal("v-$${{ secrets.B }}", ((YamlScalarNode)root["a"]).Value);
        Assert.Equal("$${{ secrets.B }}", ((YamlScalarNode)root["b"]).Value);
        Assert.Equal("$${{ github.sha }}", ((YamlScalarNode)root["c"]).Value);
    }

    [Fact]
    public void ValuesThenRender_RoundTrip_ResolvesOnlyTheChartsReferences()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["A"] = "v-${{ secrets.B }}", ["B"] = "never" };
        var handed = Load(SecretPlaceholders.SubstituteValues("a: ${{ secrets.A }}\nb: $${{ secrets.B }}", values, keepEscaped: true));
        // helm puts both values into a Secret, next to the chart's own reference to B.
        var rendered = Parse($$$"""
            apiVersion: v1
            kind: Secret
            metadata: { name: s }
            stringData: { A: "{{{((YamlScalarNode)handed["a"]).Value}}}", B: "{{{((YamlScalarNode)handed["b"]).Value}}}", C: "${{ secrets.B }}" }
            """);

        Assert.Equal(["B"], SecretPlaceholders.ScanRendered(rendered).Names);
        var data = SecretPlaceholders.SubstituteManifests(rendered, values)[0].Body["stringData"]!;
        Assert.Equal("v-${{ secrets.B }}", (string?)data["A"]);
        Assert.Equal("${{ secrets.B }}", (string?)data["B"]);
        Assert.Equal("never", (string?)data["C"]);
    }

    private static YamlMappingNode Load(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }
}
