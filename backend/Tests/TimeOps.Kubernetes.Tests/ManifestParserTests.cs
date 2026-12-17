using TimeOps.Kubernetes.Manifests;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ManifestParserTests
{
    [Fact]
    public void Parse_LeadingByteOrderMark_IsIgnored()
    {
        var manifests = ManifestParser.Parse("\uFEFFapiVersion: v1\nkind: ConfigMap\nmetadata: { name: bom }\n");

        Assert.Equal("bom", Assert.Single(manifests).Name);
    }

    [Fact]
    public void Parse_MultiDocument_SkipsEmptyAndCommentOnlyDocs()
    {
        const string yaml = """
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: a }
            ---
            ---
            # only a comment
            ---
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web, namespace: apps }
            """;

        var manifests = ManifestParser.Parse(yaml);

        Assert.Equal(["ConfigMap", "Deployment"], manifests.Select(m => m.Kind));
        Assert.Equal("apps", manifests[1].Namespace);
        Assert.Equal("apps", manifests[1].Group);
        Assert.Equal("v1", manifests[1].Version);
        Assert.Equal("", manifests[0].Group);
    }

    [Fact]
    public void Parse_KeepsUnknownFields_WithYamlTypes()
    {
        const string yaml = """
            apiVersion: example.com/v1
            kind: Widget
            metadata: { name: w }
            spec:
              foo: { bar: 1, tag: "1.10", on: true, ratio: 0.5, nothing: null }
            """;

        var body = ManifestParser.Parse(yaml).Single().Body;

        Assert.Equal("""{"bar":1,"tag":"1.10","on":true,"ratio":0.5,"nothing":null}""", body["spec"]!["foo"]!.ToJsonString());
    }

    [Theory]
    [InlineData("apiVersion: v1\nmetadata: { name: a }")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: {}")]
    [InlineData("kind: ConfigMap\nmetadata: { name: a }")]
    public void Parse_MissingKindNameOrApiVersion_Throws(string yaml)
    {
        var error = Assert.Throws<ManifestFormatException>(() => ManifestParser.Parse(yaml));

        Assert.Contains("document 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_InvalidYaml_Throws() =>
        Assert.Throws<ManifestFormatException>(() => ManifestParser.Parse("kind: [unclosed"));

    [Theory]
    [InlineData("pre-install,pre-upgrade", HookPhase.PreInstall | HookPhase.PreUpgrade)]
    [InlineData("post-install, post-upgrade", HookPhase.PostInstall | HookPhase.PostUpgrade)]
    [InlineData("pre-delete", HookPhase.Delete)]
    [InlineData("post-delete,pre-rollback", HookPhase.Delete | HookPhase.Rollback)]
    [InlineData("crd-install", HookPhase.Other)]
    [InlineData("pre-upgrade", HookPhase.PreUpgrade)]
    [InlineData("post-install", HookPhase.PostInstall)]
    [InlineData("post-upgrade", HookPhase.PostUpgrade)]
    [InlineData("test", HookPhase.Test)]
    [InlineData("test-success", HookPhase.Test)]
    public void Parse_HelmHookAnnotation_SetsHook(string annotation, HookPhase expected)
    {
        var yaml = $"apiVersion: batch/v1\nkind: Job\nmetadata:\n  name: migrate\n  annotations:\n    helm.sh/hook: {annotation}\n";

        Assert.Equal(expected, ManifestParser.Parse(yaml).Single().Hook);
    }

    [Fact]
    public void Parse_NoHook_IsNull() =>
        Assert.Null(ManifestParser.Parse("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a }").Single().Hook);
}

public sealed class HelmValuesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("replicaCount: 2\nimage: { tag: \"1.0\" }")]
    public void Validate_EmptyOrMapping_IsValid(string? yaml) => Assert.Null(TimeOps.Kubernetes.Rendering.HelmValues.Validate(yaml));

    [Theory]
    [InlineData("- a\n- b")]
    [InlineData("just text")]
    [InlineData("a: 1\n---\nb: 2")]
    [InlineData("password: [unclosed")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_NotOneMapping_IsInvalid_WithoutContent(string yaml)
    {
        var error = TimeOps.Kubernetes.Rendering.HelmValues.Validate(yaml);

        Assert.NotNull(error);
        Assert.DoesNotContain("password", error, StringComparison.Ordinal);
    }
}
