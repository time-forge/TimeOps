using System.Security.Cryptography;
using System.Text;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>A changed workspace variable rolls the workloads that read it through a ConfigMap or a Secret.</summary>
public sealed class VariableRolloutTests
{
    private const string Ns = "apps";
    private const string First = "https://a.example.com";
    private const string Second = "https://b.example.com";

    private const string EnvFrom = "containers: [ { name: c, image: x, envFrom: [ { configMapRef: { name: cfg } } ] } ]";
    private const string KeyRef = "containers: [ { name: c, image: x, env: [ { name: U, valueFrom: { configMapKeyRef: { name: cfg, key: URL } } } ] } ]";
    private const string OtherKeyRef = "containers: [ { name: c, image: x, env: [ { name: U, valueFrom: { configMapKeyRef: { name: cfg, key: OTHER } } } ] } ]";
    private const string Volume = "containers: [ { name: c, image: x } ], volumes: [ { name: v, configMap: { name: cfg } } ]";
    private const string Projected = "containers: [ { name: c, image: x } ], volumes: [ { name: v, projected: { sources: [ { configMap: { name: cfg } } ] } } ]";
    private const string SecretEnvFrom = "containers: [ { name: c, image: x, envFrom: [ { secretRef: { name: cfg } } ] } ]";

    private static string ConfigMap(string url, string? ns = null) =>
        $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: cfg{(ns is null ? "" : ", namespace: " + ns)} }}\ndata: {{ URL: \"{url}\", OTHER: fixed }}";

    private static string Secret(string url, string random = "r4nd0m") =>
        $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: cfg }}\nstringData: {{ URL: \"{url}\", ROOT: \"{random}\" }}";

    private static string Workload(string pod, string kind = "Deployment") => kind switch
    {
        "CronJob" => $"apiVersion: batch/v1\nkind: CronJob\nmetadata: {{ name: web }}\nspec: {{ jobTemplate: {{ spec: {{ template: {{ spec: {{ {pod} }} }} }} }} }}",
        "Job" => $"apiVersion: batch/v1\nkind: Job\nmetadata: {{ name: web }}\nspec: {{ template: {{ spec: {{ {pod} }} }} }}",
        _ => $"apiVersion: apps/v1\nkind: {kind}\nmetadata: {{ name: web }}\nspec: {{ template: {{ spec: {{ {pod} }} }} }}",
    };

    private static IReadOnlyList<Manifest> Parse(params string[] yaml) => [.. yaml.SelectMany(ManifestParser.Parse)];

    private static string? Annotation(IReadOnlyList<Manifest> manifests, string annotation)
    {
        var spec = manifests.Single(m => m.Name == "web").Body["spec"]!;
        return (string?)(spec["jobTemplate"]?["spec"] ?? spec)["template"]!["metadata"]?["annotations"]?[annotation];
    }

    private static string? Checksum(string source, string workload, params string[] values) =>
        Annotation(RolloutStamp.ApplyVariables(Parse(source, workload), values, Ns), RolloutStamp.VariablesChecksumAnnotation);

    [Theory]
    [InlineData(EnvFrom)]
    [InlineData(KeyRef)]
    [InlineData(Volume)]
    [InlineData(Projected)]
    public void ConfigMapRead_ChecksumFollowsTheValue(string pod)
    {
        var first = Checksum(ConfigMap(First), Workload(pod), First);

        Assert.NotNull(first);
        Assert.Equal(first, Checksum(ConfigMap(First), Workload(pod), First));
        Assert.NotEqual(first, Checksum(ConfigMap(Second), Workload(pod), Second));
    }

    [Theory]
    [InlineData("Deployment")]
    [InlineData("StatefulSet")]
    [InlineData("DaemonSet")]
    [InlineData("CronJob")]
    public void EveryWorkloadKind_IsStamped(string kind) => Assert.NotNull(Checksum(ConfigMap(First), Workload(EnvFrom, kind), First));

    [Fact]
    public void Job_Untouched() => Assert.Null(Checksum(ConfigMap(First), Workload(EnvFrom, "Job"), First));

    /// <summary>A port or a flag in a config file: short, but the pods must still see the change.</summary>
    [Fact]
    public void ShortValueInsideText_IsStamped()
    {
        var first = Checksum(ConfigMap("listen 80;"), Workload(Volume), "80");

        Assert.NotNull(first);
        Assert.NotEqual(first, Checksum(ConfigMap("listen 81;"), Workload(Volume), "81"));
    }

    [Theory]
    [InlineData("port8080x")]
    [InlineData("180")]
    [InlineData("801-8080")]
    public void ShortNumberInsideANumber_IsNot(string text) => Assert.Null(Checksum(ConfigMap(text), Workload(Volume), "80"));

    /// <summary>A unit or a prefix next to a number is the normal use of a short value (after helm: only the text is known).</summary>
    [Theory]
    [InlineData("timeout: {0}s", "30", "60")]
    [InlineData("size={0}Mi", "64", "128")]
    [InlineData("v{0}", "1", "2")]
    public void ShortNumberWithAUnit_IsStamped(string text, string before, string after)
    {
        var first = Checksum(ConfigMap(text.Replace("{0}", before, StringComparison.Ordinal)), Workload(Volume), before);

        Assert.NotNull(first);
        Assert.NotEqual(first, Checksum(ConfigMap(text.Replace("{0}", after, StringComparison.Ordinal)), Workload(Volume), after));
    }

    /// <summary>The spec's anti-goal: pods restarting on every apply although no variable changed.</summary>
    [Fact]
    public void GeneratedTextNextToTheVariable_DoesNotChangeTheChecksum()
    {
        Assert.Equal(Checksum(Secret($"pg://RANDOM-1@{First}"), Workload(SecretEnvFrom), First),
            Checksum(Secret($"pg://RANDOM-2@{First}"), Workload(SecretEnvFrom), First));
        Assert.Equal(Checksum(ConfigMap($"RANDOM-1 {First}"), Workload(EnvFrom), First),
            Checksum(ConfigMap($"RANDOM-2 {First}"), Workload(EnvFrom), First));
    }

    [Fact]
    public void TwoValuesSwapped_ChangeTheChecksum() =>
        Assert.NotEqual(Checksum(ConfigMap($"{First} {Second}"), Workload(EnvFrom), First, Second),
            Checksum(ConfigMap($"{Second} {First}"), Workload(EnvFrom), First, Second));

    /// <summary>A reference TimeOps replaced itself is known exactly: any value, next to any text, in a Secret too.</summary>
    [Theory]
    [InlineData("ConfigMap", "data", "x${{ vars.V }}y", EnvFrom)]
    [InlineData("ConfigMap", "data", "on${{ vars.V }}", Volume)]
    [InlineData("Secret", "stringData", "port=${{ vars.V }};x", SecretEnvFrom)]
    public void SubstitutedKey_IsStamped_WhateverTheText(string kind, string field, string text, string pod)
    {
        string? Run(string value)
        {
            var vars = new Dictionary<string, string> { ["V"] = value };
            var manifests = SecretPlaceholders.SubstituteManifests(
                Parse($"apiVersion: v1\nkind: {kind}\nmetadata: {{ name: cfg }}\n{field}: {{ K: \"{text}\" }}", Workload(pod)),
                new Dictionary<string, string>(), vars);
            return Annotation(RolloutStamp.ApplyVariables(manifests, [value], Ns), RolloutStamp.VariablesChecksumAnnotation);
        }

        Assert.NotNull(Run("a"));
        Assert.Equal(Run("a"), Run("a"));
        Assert.NotEqual(Run("a"), Run("b"));
    }

    /// <summary>The first hit is inside a word, the second stands alone.</summary>
    [Fact]
    public void ShortValue_LaterOccurrence_IsFound() => Assert.NotNull(Checksum(ConfigMap("8080 80"), Workload(Volume), "80"));

    [Fact]
    public void KeyRefToAnotherKey_IsNotStamped() => Assert.Null(Checksum(ConfigMap(First), Workload(OtherKeyRef), First));

    [Fact]
    public void ConfigMapInOtherNamespace_IsNotStamped() => Assert.Null(Checksum(ConfigMap(First, "other"), Workload(EnvFrom), First));

    [Fact]
    public void SecretHoldingAVariable_IsStamped_ChartRandomKeyDoesNotCount()
    {
        var first = Checksum(Secret(First, "r4nd0m-1"), Workload(SecretEnvFrom), First);

        Assert.NotNull(first);
        Assert.Equal(first, Checksum(Secret(First, "r4nd0m-2"), Workload(SecretEnvFrom), First));
        Assert.NotEqual(first, Checksum(Secret(Second, "r4nd0m-1"), Workload(SecretEnvFrom), Second));
    }

    /// <summary>A generated password in a Secret must not be taken for a short variable that happens to stand in it.</summary>
    [Fact]
    public void ShortValueInsideSecretText_IsNotStamped() => Assert.Null(Checksum(Secret("x", "a/80+b"), Workload(SecretEnvFrom), "80"));

    /// <summary>An upgrade must not restart running workloads: the hashed text of the secrets checksum is fixed.</summary>
    [Fact]
    public void SecretsChecksum_IsTheOneOfEarlierVersions_AndVariablesLeaveItAlone()
    {
        var stamped = RolloutStamp.Apply(Parse(Secret("newpass"), Workload(SecretEnvFrom)), ["newpass"], Ns);
        var both = RolloutStamp.ApplyVariables(stamped, ["newpass"], Ns);

        var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("cfg\0URL\0newpass")));
        Assert.Equal(expected, Annotation(stamped, RolloutStamp.ChecksumAnnotation));
        Assert.Equal(expected, Annotation(both, RolloutStamp.ChecksumAnnotation));
        Assert.NotNull(Annotation(both, RolloutStamp.VariablesChecksumAnnotation));
    }

    [Fact]
    public void NoVariables_ReturnsTheInput()
    {
        var manifests = Parse(ConfigMap(First), Workload(EnvFrom));

        Assert.Same(manifests, RolloutStamp.ApplyVariables(manifests, [], Ns));
    }
}
