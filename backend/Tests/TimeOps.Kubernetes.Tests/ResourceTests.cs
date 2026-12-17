using System.Net;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ResourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Obj(string yaml) => ManifestParser.Parse(yaml).Single().Body;

    private const string SecretYaml = """
        apiVersion: v1
        kind: Secret
        metadata:
          name: db
          namespace: apps
          annotations:
            kubectl.kubernetes.io/last-applied-configuration: '{"data":{"password":"aHVudGVyMg=="}}'
          managedFields: [{ manager: kubectl }]
        type: Opaque
        data:
          password: aHVudGVyMg==
          user: YQ==
        stringData:
          token: s3cret
        """;

    [Fact]
    public void Catalog_FindsKnownSlugs_Only()
    {
        Assert.Equal("Deployment", ResourceKinds.Find("deployments")!.Kind);
        Assert.Equal("persistentvolumeclaims", ResourceKinds.Find("pvcs")!.Plural);
        Assert.Null(ResourceKinds.Find("widgets"));
        Assert.Equal("/api/v1/namespaces/apps/pods", ResourceKinds.CollectionPath(ResourceKinds.Pod, "apps"));
        Assert.Equal("/api/v1/pods", ResourceKinds.CollectionPath(ResourceKinds.Pod, null));
        Assert.Equal("/api/v1/nodes/n1", ResourceKinds.ObjectPath(ResourceKinds.Node, "ignored", "n1"));
        Assert.Equal("/apis/networking.k8s.io/v1/ingresses", ResourceKinds.CollectionPath(ResourceKinds.Ingress, null));
        Assert.True(ResourceKinds.Secret.Allows(ResourceActions.Edit));
        Assert.False(ResourceKinds.Node.Allows(ResourceActions.Edit));
        Assert.True(ResourceKinds.Deployment.Allows(ResourceActions.Scale));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Sanitize_Secret_KeepsKeyNamesAndSizes_NeverValues()
    {
        var result = ResourceSanitizer.Sanitize(ResourceKinds.Secret, Obj(SecretYaml));

        var json = result.Body.ToJsonString();
        Assert.DoesNotContain("aHVudGVyMg", json, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("last-applied", json, StringComparison.Ordinal);
        Assert.DoesNotContain("managedFields", json, StringComparison.Ordinal);
        Assert.Null(result.Body["stringData"]);
        Assert.Equal([new SecretKeyInfo("password", 7), new SecretKeyInfo("token", 6), new SecretKeyInfo("user", 1)], result.SecretKeys);
        Assert.Equal(ResourceSanitizer.HiddenValue(7), (string?)result.Body["data"]!["password"]);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Sanitize_HelmReleaseSecret_HidesTheRelease()
    {
        var release = Obj("""
            apiVersion: v1
            kind: Secret
            metadata: { name: sh.helm.release.v1.web.v1, namespace: apps }
            type: helm.sh/release.v1
            data: { release: SDRzSUFBQUFBQUFBLzZ4VzNXN2pSaEsr }
            """);

        var json = ResourceSanitizer.Sanitize(ResourceKinds.Secret, release).Body.ToJsonString();

        Assert.DoesNotContain("SDRzSUFB", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Sanitize_ListItemWithoutKind_IsStillASecret()
    {
        // Items of a LIST response carry no kind / apiVersion.
        var item = (JsonObject)JsonNode.Parse("""{"metadata":{"name":"db"},"type":"Opaque","data":{"password":"aHVudGVyMg=="}}""")!;

        var result = ResourceSanitizer.Sanitize(ResourceKinds.Secret, item);

        Assert.DoesNotContain("aHVudGVyMg", result.Body.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal([new SecretKeyInfo("password", 7)], result.SecretKeys);
    }

    [Fact]
    public void Sanitize_RevealForEditor_KeepsBase64Data_DropsStringDataAndLastApplied()
    {
        var body = ResourceSanitizer.ForEditor(ResourceKinds.Secret, Obj(SecretYaml), revealSecretData: true);

        Assert.Equal("aHVudGVyMg==", (string?)body["data"]!["password"]);
        Assert.Null(body["stringData"]);
        Assert.DoesNotContain("last-applied", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void SecretData_DecodesText_FlagsBinary_AndBuildsConditionalPatch()
    {
        var secret = (JsonObject)JsonNode.Parse("""{"data":{"pw":"cEBzcyJ3b3JkLTEyMw==","bin":"//79"},"stringData":{"extra":"x"}}""")!;

        var values = SecretData.Decode(secret);

        Assert.Equal([new SecretValue("bin", null, 3), new SecretValue("extra", "x", 1), new SecretValue("pw", "p@ss\"word-123", 13)], values);
        Assert.True(values[0].Binary);
        var patch = SecretData.Patch("7", new Dictionary<string, string> { ["pw"] = "new" }, ["old"]);
        Assert.Equal("""{"metadata":{"resourceVersion":"7"},"data":{"pw":"bmV3","old":null}}""", patch.ToJsonString());
        Assert.Throws<SecretDataException>(() => SecretData.Patch("7", new Dictionary<string, string> { ["bad key"] = "v" }, []));
        Assert.True(SecretData.IsValidKey("DB_PASSWORD.v-1"));
        Assert.False(SecretData.IsValidKey(""));
    }

    [Fact]
    public void ConfigMapData_ReadsTextAndBinary_PatchDropsKeysFromTheirMap()
    {
        var map = (JsonObject)JsonNode.Parse("""{"data":{"b":"two\nlines","a":"x"},"binaryData":{"logo":"//79"}}""")!;

        var values = ConfigMapData.Read(map);

        Assert.Equal([new ConfigMapValue("a", "x", 1), new ConfigMapValue("b", "two\nlines", 9), new ConfigMapValue("logo", null, 3)], values);
        Assert.True(values[2].Binary);
        var patch = ConfigMapData.Patch(map, "7", new Dictionary<string, string> { ["a"] = "y", ["NEW"] = "n" }, ["b", "logo"]);
        Assert.Equal("""{"metadata":{"resourceVersion":"7"},"data":{"a":"y","NEW":"n","b":null},"binaryData":{"logo":null}}""",
            patch.ToJsonString());
        Assert.Equal("""{"metadata":{"resourceVersion":"7"},"data":{"logo":"text now"},"binaryData":{"logo":null}}""",
            ConfigMapData.Patch(map, "7", new Dictionary<string, string> { ["logo"] = "text now" }, []).ToJsonString());
        Assert.Throws<ArgumentException>(() => ConfigMapData.Patch(map, "7", new Dictionary<string, string> { ["bad key"] = "v" }, []));
    }

    [Fact]
    public void Sanitize_ConfigMap_KeepsData_DropsLastApplied()
    {
        var map = Obj("""
            apiVersion: v1
            kind: ConfigMap
            metadata:
              name: cfg
              annotations: { kubectl.kubernetes.io/last-applied-configuration: x, team: a }
              managedFields: [{ manager: timeops }]
            data: { mode: fast }
            """);

        var result = ResourceSanitizer.Sanitize(ResourceKinds.ConfigMap, map);

        Assert.Null(result.SecretKeys);
        Assert.Equal("fast", (string?)result.Body["data"]!["mode"]);
        Assert.Equal("a", (string?)result.Body["metadata"]!["annotations"]!["team"]);
        Assert.Null(result.Body["metadata"]!["annotations"]![ResourceSanitizer.LastAppliedAnnotation]);
        Assert.Null(result.Body["metadata"]!["managedFields"]);
    }

    [Fact]
    public void YamlWriter_RoundTrips_TypesAndMultilineStrings()
    {
        var original = Obj("""
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: cfg, labels: { version: "1.10", enabled: "true", empty: "", flag: "yes" } }
            data:
              script: |
                echo one
                echo two
              port: "8080"
            spec: { replicas: 3, ratio: 0.5, on: true, nothing: null, list: [], items: [a, 1] }
            """);

        var yaml = YamlWriter.Write(original);
        var back = ManifestParser.Parse(yaml).Single().Body;

        Assert.True(JsonNode.DeepEquals(original, back), yaml);
        Assert.Contains("script: |", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("...", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Edit_KeepsIdentity_RestoresLastApplied_SetsResourceVersion()
    {
        var live = Obj("""
            apiVersion: v1
            kind: ConfigMap
            metadata:
              name: cfg
              namespace: apps
              resourceVersion: "7"
              annotations: { kubectl.kubernetes.io/last-applied-configuration: '{"x":1}' }
            data: { a: "1" }
            """);
        const string edited = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg }\ndata: { a: \"2\" }\n";

        var body = ResourceEdit.Prepare(ResourceKinds.ConfigMap, "apps", "cfg", edited, "7", live);

        Assert.Equal("apps", (string?)body["metadata"]!["namespace"]);
        Assert.Equal("7", (string?)body["metadata"]!["resourceVersion"]);
        Assert.Equal("{\"x\":1}", (string?)body["metadata"]!["annotations"]![ResourceSanitizer.LastAppliedAnnotation]);
        Assert.Equal("2", (string?)body["data"]!["a"]);
    }

    [Theory]
    [InlineData("apiVersion: v1\nkind: Secret\nmetadata: { name: cfg }\n", "kind")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: other }\n", "metadata.name")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, namespace: other }\n", "metadata.namespace")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg }\n---\napiVersion: v1\nkind: ConfigMap\nmetadata: { name: b }\n", "exactly one")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: [", "invalid YAML")]
    public void Edit_InvalidChange_Throws(string yaml, string expected)
    {
        var live = Obj("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, namespace: apps }\n");

        var error = Assert.Throws<ResourceEditException>(() => ResourceEdit.Prepare(ResourceKinds.ConfigMap, "apps", "cfg", yaml, "1", live));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkloadPatches_RestartAndScale()
    {
        var restart = WorkloadPatches.Restart(new DateTime(2026, 11, 11, 8, 30, 0, DateTimeKind.Utc));
        Assert.Equal("2026-11-11T08:30:00Z", (string?)restart["spec"]!["template"]!["metadata"]!["annotations"]![WorkloadPatches.RestartedAtAnnotation]);
        Assert.Equal(3, (int?)WorkloadPatches.Scale(3)["spec"]!["replicas"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkloadPatches.Scale(WorkloadPatches.MaxReplicas + 1));
    }

    [Fact]
    public void PodLogs_Path_HasCapsAndOptions()
    {
        var path = PodLogs.Path("apps", "web-1", new PodLogOptions("app", 200, 60, true, true));

        Assert.Equal("/api/v1/namespaces/apps/pods/web-1/log?tailLines=200&limitBytes=1048576&container=app&sinceSeconds=60&previous=true&timestamps=true", path);
        Assert.Throws<ArgumentOutOfRangeException>(() => PodLogs.Path("apps", "p", new PodLogOptions(null, PodLogs.MaxTailLines + 1, null, false, false)));
    }

    [Fact]
    public async Task List_FollowsContinue_AndStopsAtCap()
    {
        var api = new StubKubernetesApi()
            .On("GET", "/api/v1/pods?limit=3", HttpStatusCode.OK, """{"metadata":{"continue":"c1"},"items":[{"metadata":{"name":"a"}},{"metadata":{"name":"b"}}]}""")
            .On("GET", "/api/v1/pods?limit=1&continue=c1", HttpStatusCode.OK, """{"metadata":{"continue":"c2"},"items":[{"metadata":{"name":"c"}}]}""");
        await using var session = api.Session();

        var (items, truncated) = await session.Rest.ListAsync("/api/v1/pods", 3, Ct);

        Assert.Equal(["a", "b", "c"], items.Select(i => (string?)i["metadata"]!["name"]));
        Assert.True(truncated);
    }

    [Fact]
    public async Task List_SinglePage_IsNotTruncated()
    {
        var api = new StubKubernetesApi()
            .Put("/api/v1/namespaces/apps/configmaps/a", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a }")
            .Put("/api/v1/namespaces/other/configmaps/b", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: b }");
        await using var session = api.Session();

        var (all, truncated) = await session.Rest.ListAsync("/api/v1/configmaps", ResourceKinds.ListCap, Ct);
        var (inApps, _) = await session.Rest.ListAsync("/api/v1/namespaces/apps/configmaps", ResourceKinds.ListCap, Ct);

        Assert.Equal(2, all.Count);
        Assert.False(truncated);
        Assert.Equal("a", (string?)Assert.Single(inApps)["metadata"]!["name"]);
        Assert.Contains(api.Requests, r => r.PathAndQuery == "/api/v1/configmaps?limit=500");
    }

    [Fact]
    public async Task Replace_StaleResourceVersion_Is409_AsUiFieldManager()
    {
        var api = new StubKubernetesApi()
            .Put("/api/v1/namespaces/apps/configmaps/a", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a, resourceVersion: \"5\" }");
        await using var session = api.Session();
        var body = Obj("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a, namespace: apps, resourceVersion: \"4\" }");

        var error = await Assert.ThrowsAsync<KubeApiException>(() => session.Rest.ReplaceAsync("/api/v1/namespaces/apps/configmaps/a", body, Ct));

        Assert.Equal(HttpStatusCode.Conflict, error.Status);
        Assert.Contains(api.Requests, r => r.Method == "PUT" && r.PathAndQuery.EndsWith("?fieldManager=timeops-ui", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Patch_Merges_AsUiFieldManager()
    {
        var api = new StubKubernetesApi()
            .Put("/apis/apps/v1/namespaces/apps/deployments/web", "apiVersion: apps/v1\nkind: Deployment\nmetadata: { name: web }\nspec: { replicas: 1 }");
        await using var session = api.Session();

        await session.Rest.PatchAsync("/apis/apps/v1/namespaces/apps/deployments/web/scale", WorkloadPatches.Scale(4), KubeRest.MergePatchContentType, Ct);

        Assert.Equal(4, (int?)api.Objects["/apis/apps/v1/namespaces/apps/deployments/web"]["spec"]!["replicas"]);
        var request = Assert.Single(api.Requests);
        Assert.Equal(("PATCH", "application/merge-patch+json"), (request.Method, request.ContentType));
        Assert.EndsWith("fieldManager=timeops-ui", request.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_WithUid_DeletesOnlyThatObject()
    {
        const string path = "/api/v1/namespaces/apps/pods/db-0";
        var api = new StubKubernetesApi().Put(path, "apiVersion: v1\nkind: Pod\nmetadata: { name: db-0, uid: new-uid }");
        await using var session = api.Session();

        var stale = await Assert.ThrowsAsync<KubeApiException>(() => session.Rest.DeleteAsync(path, "old-uid", Ct));

        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.True(api.Objects.ContainsKey(path));
        var request = Assert.Single(api.Requests);
        Assert.Equal("""{"apiVersion":"v1","kind":"DeleteOptions","preconditions":{"uid":"old-uid"}}""", request.Body);
        Assert.True(await session.Rest.DeleteAsync(path, "new-uid", Ct));
        Assert.False(api.Objects.ContainsKey(path));
        Assert.False(await session.Rest.DeleteAsync(path, "new-uid", Ct));

        // Without a uid (deploy prune, uninstall): no body, as before.
        await session.Rest.DeleteAsync("/api/v1/namespaces/apps/pods/other", Ct);
        Assert.Null(api.Requests[^1].Body);
    }

    [Fact]
    public async Task GetText_MissingPod_IsNull_BadContainer_Throws()
    {
        var api = new StubKubernetesApi()
            .On("GET", "/api/v1/namespaces/apps/pods/web/log", HttpStatusCode.BadRequest,
                """{"kind":"Status","status":"Failure","reason":"BadRequest","message":"container x is not valid for pod web","code":400}""")
            .On("GET", "/api/v1/namespaces/apps/pods/ok/log", _ => (HttpStatusCode.OK, "line 1\nline 2\n"));
        await using var session = api.Session();

        Assert.Null(await session.Rest.GetTextAsync("/api/v1/namespaces/apps/pods/gone/log", Ct));
        Assert.Equal("line 1\nline 2\n", await session.Rest.GetTextAsync("/api/v1/namespaces/apps/pods/ok/log?tailLines=5", Ct));
        var error = await Assert.ThrowsAsync<KubeApiException>(() => session.Rest.GetTextAsync("/api/v1/namespaces/apps/pods/web/log?container=x", Ct));
        Assert.Contains("not valid", error.Message, StringComparison.Ordinal);
    }
}
