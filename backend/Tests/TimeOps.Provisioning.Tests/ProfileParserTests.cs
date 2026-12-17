using TimeOps.Provisioning.Profiles;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class ProfileParserTests
{
    private const string Source = "test.yaml";

    private const string Valid = """
        apiVersion: timeops/v1
        kind: Profile
        metadata:
          name: demo
          description: Demo profile
        spec:
          supports:
            os: [ubuntu, debian]
            arch: [amd64]
          inputs:
            version: { type: string, required: true, description: Pinned version }
            port: { type: int, default: "22" }
            token: { type: string, sensitive: true }
          steps:
            - name: Install thing
              check: thing --version
              run: install-thing "$TIMEOPS_INPUT_VERSION"
              become: true
              verifyConnectivity: true
              timeoutSeconds: 60
            - name: Read token
              key: read-token
              run: cat /etc/token
              output: node_token
              sensitive: true
        """;

    [Fact]
    public void Parse_Valid_ReadsEverything()
    {
        var profile = ProfileParser.Parse(Valid, Source);

        Assert.Equal("demo", profile.Name);
        Assert.Equal("Demo profile", profile.Description);
        Assert.Equal(["ubuntu", "debian"], profile.Supports.Os);
        Assert.Equal(["version", "port", "token"], profile.Inputs.Select(i => i.Name));
        Assert.True(profile.Inputs[0].Required);
        Assert.Equal(ProfileInputTypes.Int, profile.Inputs[1].Type);
        Assert.Equal("22", profile.Inputs[1].Default);
        Assert.True(profile.Inputs[2].Sensitive);
        Assert.Equal("install-thing", profile.Steps[0].Key);
        Assert.True(profile.Steps[0].Become);
        Assert.True(profile.Steps[0].VerifyConnectivity);
        Assert.Equal(60, profile.Steps[0].TimeoutSeconds);
        Assert.Equal("read-token", profile.Steps[1].Key);
        Assert.Equal("node_token", profile.Steps[1].Output);
        Assert.True(profile.Steps[1].Sensitive);
        Assert.False(string.IsNullOrEmpty(profile.ContentHash));
    }

    [Theory]
    [InlineData("    unknownKey: 1\n", "unknownKey")]
    [InlineData("", null)]
    public void Parse_UnknownKey_IsAnErrorNamingTheSource(string extra, string? expected)
    {
        var yaml = Valid.Replace("    - name: Install thing\n", "    - name: Install thing\n  " + extra);
        if (expected is null) return;

        var error = Assert.Throws<ProfileFormatException>(() => ProfileParser.Parse(yaml, Source));

        Assert.Contains(Source, error.Message, StringComparison.Ordinal);
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("apiVersion: timeops/v1", "apiVersion: timeops/v9", "apiVersion")]
    [InlineData("kind: Profile", "kind: Playbook", "kind")]
    [InlineData("  name: demo", "  name: \"\"", "metadata.name")]
    [InlineData("port: { type: int, default: \"22\" }", "port: { type: date }", "type")]
    [InlineData("port: { type: int, default: \"22\" }", "port: { type: int, default: abc }", "default")]
    [InlineData("      key: read-token\n", "      key: install-thing\n", "duplicate")]
    [InlineData("      check: thing --version\n      run: install-thing \"$TIMEOPS_INPUT_VERSION\"\n", "", "check")]
    public void Parse_InvalidContent_IsAnError(string from, string to, string expected)
    {
        var error = Assert.Throws<ProfileFormatException>(() => ProfileParser.Parse(Valid.Replace(from, to), Source));

        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuiltIns_AllParse()
    {
        var catalog = ProfileCatalog.LoadBuiltIns();

        Assert.Contains(catalog.All, p => p.Name == "hello");
        Assert.Contains(catalog.All, p => p.Name == "base");
        Assert.Contains(catalog.All, p => p.Name == "k3s-server");
        Assert.NotNull(catalog.Find("k3s-server")!.Inputs.Single(i => i.Name == "version"));
    }

    [Theory]
    [InlineData("ubuntu", "amd64", true)]
    [InlineData("alpine", "amd64", false)]
    [InlineData("debian", "arm64", false)]
    public void Supports_ChecksOsAndArch(string os, string arch, bool expected) =>
        Assert.Equal(expected, ProfileParser.Parse(Valid, Source).Supports.Allows(os, arch));

    [Fact]
    public void SyntaxError_CarriesLine()
    {
        const string yaml = "apiVersion: timeops/v1\nkind: Profile\nmetadata: { name: t }\nspec:\n  steps:\n   - name: a\n  run: x\n";

        var error = Assert.Throws<ProfileFormatException>(() => ProfileParser.Parse(yaml, "t.yaml"));

        Assert.NotNull(error.Line);
        Assert.InRange(error.Line!.Value, 5, 7);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void SensitiveInputWithDefault_IsRejected()
    {
        const string yaml = "apiVersion: timeops/v1\nkind: Profile\nmetadata: { name: t }\nspec:\n  inputs:\n    token: { sensitive: true, default: abc }\n  steps:\n    - { name: a, run: x }\n";

        var error = Assert.Throws<ProfileFormatException>(() => ProfileParser.Parse(yaml, "t.yaml"));

        Assert.Contains("spec.inputs.token.default", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Catalog_FindYaml_ReturnsTheEmbeddedFile()
    {
        var catalog = ProfileCatalog.LoadBuiltIns();

        Assert.Contains("kind: Profile", catalog.FindYaml("hello"), StringComparison.Ordinal);
        Assert.Null(catalog.FindYaml("nope"));
    }
}
