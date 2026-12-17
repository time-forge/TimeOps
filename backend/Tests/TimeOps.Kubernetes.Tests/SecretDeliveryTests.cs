using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>Rollout checksum, leak scan and masking over rendered manifests holding store values.</summary>
public sealed class SecretDeliveryTests
{
    private const string Ns = "apps";

    private static IReadOnlyList<Manifest> Render(params string[] yaml) => [.. yaml.SelectMany(ManifestParser.Parse)];

    private static string Secret(string value) => $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: db }}\nstringData: {{ P: \"{value}\", OTHER: plain }}";

    private const string WebReadsKey = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { template: { metadata: { labels: { app: web } }, spec: { containers: [ { name: web, image: nginx, env: [ { name: P, valueFrom: { secretKeyRef: { name: db, key: P } } } ] } ] } } }
        """;

    private const string Unrelated = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: other }
        spec: { template: { spec: { containers: [ { name: o, image: nginx } ] } } }
        """;

    private static string? Checksum(Manifest workload, params string[] templatePath)
    {
        var node = workload.Body["spec"];
        foreach (var part in templatePath) node = node?[part];
        return (string?)node?["metadata"]?["annotations"]?[RolloutStamp.ChecksumAnnotation];
    }

    private static Manifest Named(IReadOnlyList<Manifest> manifests, string name) => manifests.Single(m => m.Name == name);

    [Fact]
    public void Stamp_WorkloadReadingSecret_GetsChecksum_ChangesWithValue()
    {
        var first = RolloutStamp.Apply(Render(Secret("newpass"), WebReadsKey), ["newpass"], Ns);
        var second = RolloutStamp.Apply(Render(Secret("newer-pass"), WebReadsKey), ["newer-pass"], Ns);
        var same = RolloutStamp.Apply(Render(Secret("newpass"), WebReadsKey), ["newpass"], Ns);

        var checksum = Checksum(Named(first, "web"), "template");
        Assert.NotNull(checksum);
        Assert.Equal(64, checksum!.Length);
        Assert.DoesNotContain("newpass", Named(first, "web").Body.ToJsonString(), StringComparison.Ordinal);
        Assert.NotEqual(checksum, Checksum(Named(second, "web"), "template"));
        Assert.Equal(checksum, Checksum(Named(same, "web"), "template"));
        Assert.Equal("web", (string?)Named(first, "web").Body["spec"]!["template"]!["metadata"]!["labels"]!["app"]);
    }

    [Fact]
    public void Stamp_UnrelatedWorkload_Untouched_InputNotMutated()
    {
        var input = Render(Secret("newpass"), WebReadsKey, Unrelated);

        var result = RolloutStamp.Apply(input, ["newpass"], Ns);

        Assert.Null(Checksum(Named(result, "other"), "template"));
        Assert.Null(Checksum(Named(input, "web"), "template"));
    }

    [Fact]
    public void Stamp_SecretWithoutStoreValues_NoChecksum() =>
        Assert.Null(Checksum(Named(RolloutStamp.Apply(Render(Secret("plain-value"), WebReadsKey), ["newpass"], Ns), "web"), "template"));

    [Fact]
    public void Stamp_EnvFromAndVolumes_StatefulSetDaemonSetCronJob()
    {
        var result = RolloutStamp.Apply(Render(Secret("newpass"), """
            apiVersion: apps/v1
            kind: StatefulSet
            metadata: { name: sts }
            spec: { template: { spec: { containers: [ { name: c, image: x, envFrom: [ { secretRef: { name: db } } ] } ] } } }
            ---
            apiVersion: apps/v1
            kind: DaemonSet
            metadata: { name: ds }
            spec: { template: { spec: { containers: [ { name: c, image: x } ], volumes: [ { name: v, secret: { secretName: db } } ] } } }
            ---
            apiVersion: batch/v1
            kind: CronJob
            metadata: { name: cron }
            spec: { schedule: "* * * * *", jobTemplate: { spec: { template: { spec: { containers: [ { name: c, image: x } ], volumes: [ { name: v, projected: { sources: [ { secret: { name: db } } ] } } ] } } } } }
            """), ["newpass"], Ns);

        Assert.NotNull(Checksum(Named(result, "sts"), "template"));
        Assert.NotNull(Checksum(Named(result, "ds"), "template"));
        Assert.NotNull(Checksum(Named(result, "cron"), "jobTemplate", "spec", "template"));
    }

    [Fact]
    public void Stamp_Job_Untouched()
    {
        var result = RolloutStamp.Apply(Render(Secret("newpass"), """
            apiVersion: batch/v1
            kind: Job
            metadata: { name: once }
            spec: { template: { spec: { restartPolicy: Never, containers: [ { name: c, image: x, envFrom: [ { secretRef: { name: db } } ] } ] } } }
            """), ["newpass"], Ns);

        Assert.Null(Checksum(Named(result, "once"), "template"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Leak_EnvValue_And_ConfigMap_Reported_SecretDataNot()
    {
        var leaks = LeakScanner.Find(Render(Secret("newpass"), """
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web }
            spec: { template: { spec: { containers: [ { name: web, image: nginx, env: [ { name: P, value: "newpass" } ] } ] } } }
            ---
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: cfg }
            data: { url: "postgres://a:newpass@db" }
            """), new Dictionary<string, string> { ["DB_PASSWORD"] = "newpass", ["PIN"] = "123" });

        Assert.Equal([("ConfigMap/cfg", "DB_PASSWORD"), ("Deployment/web", "DB_PASSWORD")], leaks.Order());
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Leak_ShortValue_Ignored() =>
        Assert.Empty(LeakScanner.Find(Render("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }\ndata: { a: \"123\" }"),
            new Dictionary<string, string> { ["PIN"] = "123" }));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Mask_LongestFirst_ShortIgnored()
    {
        var mask = new ValueMask(["pass", "password-long", "ab"]);

        Assert.Equal("x **** y **** z ab", mask.Mask("x password-long y pass z ab"));
        Assert.Equal("", mask.Mask(""));
    }

    [Theory]
    [InlineData("ab\"cd\\x1234", "error: value \"ab\\\"cd\\\\x1234\" is invalid")]   // JSON / Go %q: \" and \\
    [InlineData("line-one\nline-two", "got \"line-one\\nline-two\"")]                // escaped newline
    [InlineData("tab\there-pass", "got \"tab\\there-pass\"")]                        // escaped tab
    [InlineData("<a&b>pass", "got \"\\u003ca\\u0026b\\u003epass\"")]              // Go encoding/json HTML escapes
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Mask_EscapedForms_AreMasked(string value, string text)
    {
        var masked = new ValueMask([value]).Mask(text);

        Assert.Contains(ValueMask.Masked, masked, StringComparison.Ordinal);
        Assert.DoesNotContain("pass", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("x1234", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("line-two", masked, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Mask_MultiLineValue_EachLineMasked_ShortLinesIgnored()
    {
        var mask = new ValueMask(["-----BEGIN KEY-----\nMIIEsecretline\nab\n-----END KEY-----\n"]);

        Assert.Equal("log: ****", mask.Mask("log: MIIEsecretline"));
        Assert.Equal("keep ab", mask.Mask("keep ab"));
    }

    private const string WebInNamespaceReadsAll = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web, namespace: apps }
        spec: { template: { spec: { containers: [ { name: web, image: nginx, envFrom: [ { secretRef: { name: db } } ] } ] } } }
        """;

    [Fact]
    public void Stamp_WorkloadWithNamespace_SecretWithout_IsStamped()
    {
        var first = RolloutStamp.Apply(Render(Secret("newpass"), WebInNamespaceReadsAll), ["newpass"], Ns);
        var second = RolloutStamp.Apply(Render(Secret("newer-pass"), WebInNamespaceReadsAll), ["newer-pass"], Ns);

        Assert.NotNull(Checksum(Named(first, "web"), "template"));
        Assert.NotEqual(Checksum(Named(first, "web"), "template"), Checksum(Named(second, "web"), "template"));
    }

    [Fact]
    public void Stamp_SecretInOtherNamespace_NotStamped()
    {
        var secret = "apiVersion: v1\nkind: Secret\nmetadata: { name: db, namespace: other }\nstringData: { P: newpass }";

        var result = RolloutStamp.Apply(Render(secret, WebInNamespaceReadsAll), ["newpass"], Ns);

        Assert.Null(Checksum(Named(result, "web"), "template"));
    }

    [Fact]
    public void Stamp_ChartRandomKey_DoesNotChangeChecksum()
    {
        static string WithRandom(string random) =>
            $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: db }}\nstringData: {{ P: newpass, ROOT: \"{random}\" }}";

        var first = RolloutStamp.Apply(Render(WithRandom("r4nd0m-1"), WebInNamespaceReadsAll), ["newpass"], Ns);
        var second = RolloutStamp.Apply(Render(WithRandom("r4nd0m-2"), WebInNamespaceReadsAll), ["newpass"], Ns);

        Assert.NotNull(Checksum(Named(first, "web"), "template"));
        Assert.Equal(Checksum(Named(first, "web"), "template"), Checksum(Named(second, "web"), "template"));
    }

    [Fact]
    public void Stamp_ShortStoreValue_WholeValue_IsStamped()
    {
        var first = RolloutStamp.Apply(Render(Secret("abc"), WebReadsKey), ["abc"], Ns);
        var second = RolloutStamp.Apply(Render(Secret("xyz"), WebReadsKey), ["xyz"], Ns);

        Assert.NotNull(Checksum(Named(first, "web"), "template"));
        Assert.NotEqual(Checksum(Named(first, "web"), "template"), Checksum(Named(second, "web"), "template"));
    }
}
