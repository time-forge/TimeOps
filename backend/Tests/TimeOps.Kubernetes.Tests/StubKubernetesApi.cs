using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Kubernetes.Tests;

/// <summary>
/// A fake Kubernetes API in the client's handler pipeline: answers from a table (method + path, query ignored unless
/// registered with it), records every request, and keeps an in-memory object store for GET/PATCH/DELETE of objects.
/// </summary>
public sealed class StubKubernetesApi : DelegatingHandler
{
    public sealed record Request(string Method, string PathAndQuery, string? ContentType, string? Body, string? Authorization = null);

    private readonly Dictionary<string, Func<Request, (HttpStatusCode, string)>> _routes = new(StringComparer.Ordinal);

    public List<Request> Requests { get; } = [];

    /// <summary>Status the "controller" reports once an object is applied (by path).</summary>
    public Dictionary<string, JsonObject> StatusAfterApply { get; } = new(StringComparer.Ordinal);

    /// <summary>Objects by path (e.g. /apis/apps/v1/namespaces/apps/deployments/web).</summary>
    public Dictionary<string, JsonObject> Objects { get; } = new(StringComparer.Ordinal);

    public StubKubernetesApi On(string method, string path, HttpStatusCode status, string body) =>
        On(method, path, _ => (status, body));

    public StubKubernetesApi On(string method, string path, Func<Request, (HttpStatusCode, string)> answer)
    {
        _routes[$"{method} {path}"] = answer;
        return this;
    }

    /// <summary>Discovery for the kinds the tests use.</summary>
    public StubKubernetesApi WithDiscovery()
    {
        On("GET", "/api/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"v1","resources":[
              {"name":"namespaces","kind":"Namespace","namespaced":false},
              {"name":"configmaps","kind":"ConfigMap","namespaced":true},
              {"name":"secrets","kind":"Secret","namespaced":true},
              {"name":"services","kind":"Service","namespaced":true},
              {"name":"persistentvolumeclaims","kind":"PersistentVolumeClaim","namespaced":true},
              {"name":"pods","kind":"Pod","namespaced":true},
              {"name":"pods/log","kind":"Pod","namespaced":true}]}
            """);
        On("GET", "/apis/apps/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"apps/v1","resources":[
              {"name":"deployments","kind":"Deployment","namespaced":true},
              {"name":"statefulsets","kind":"StatefulSet","namespaced":true},
              {"name":"daemonsets","kind":"DaemonSet","namespaced":true}]}
            """);
        On("GET", "/apis/batch/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"batch/v1","resources":[{"name":"jobs","kind":"Job","namespaced":true}]}
            """);
        On("GET", "/apis/apiextensions.k8s.io/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"apiextensions.k8s.io/v1","resources":[
              {"name":"customresourcedefinitions","kind":"CustomResourceDefinition","namespaced":false}]}
            """);
        On("GET", "/apis/example.com/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"example.com/v1","resources":[{"name":"widgets","kind":"Widget","namespaced":true}]}
            """);
        On("GET", "/apis/networking.k8s.io/v1", HttpStatusCode.OK, """
            {"kind":"APIResourceList","groupVersion":"networking.k8s.io/v1","resources":[{"name":"ingresses","kind":"Ingress","namespaced":true}]}
            """);
        On("GET", "/api/v1/nodes", HttpStatusCode.OK, """
            {"kind":"NodeList","apiVersion":"v1","metadata":{},"items":[{"metadata":{"name":"node-1"}},{"metadata":{"name":"node-2"}}]}
            """);
        On("GET", "/version", HttpStatusCode.OK, """{"major":"1","minor":"37","gitVersion":"v1.37.1+k3s1"}""");
        return this;
    }

    /// <summary>The test kubeconfig (server https://127.0.0.1:6443, bearer token <c>test-token</c>).</summary>
    public static string Kubeconfig => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "kubeconfig.yaml"));

    public ClusterSession Session() => ClusterSession.FromKubeconfig(Kubeconfig, null, null, Handler());

    /// <summary>A new handler over this stub per session (a session disposes its handlers; the stub's state stays).</summary>
    public DelegatingHandler Handler() => new Forwarder(this);

    private sealed class Forwarder(StubKubernetesApi stub) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => stub.HandleAsync(request, ct);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => HandleAsync(request, ct);

    private readonly Lock _gate = new();

    public async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var recorded = new Request(request.Method.Method, request.RequestUri!.PathAndQuery, request.Content?.Headers.ContentType?.MediaType, body,
            request.Headers.Authorization?.ToString());
        lock (_gate) Requests.Add(recorded);
        var path = request.RequestUri.AbsolutePath.Length > 1 ? request.RequestUri.AbsolutePath.TrimEnd('/') : "/";
        (HttpStatusCode, string) answer;
        lock (_gate)
            answer = _routes.TryGetValue($"{recorded.Method} {recorded.PathAndQuery}", out var exact) ? exact(recorded)
                : _routes.TryGetValue($"{recorded.Method} {path}", out var route) ? route(recorded)
                : Store(recorded, path);
        var (status, json) = answer;
        return new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    /// <summary>Seeds an object from YAML at its REST path.</summary>
    public StubKubernetesApi Put(string path, string yaml)
    {
        var body = TimeOps.Kubernetes.Manifests.ManifestParser.Parse(yaml).Single().Body;
        var parts = path.Split('/');
        var nsIndex = Array.IndexOf(parts, "namespaces");
        if (nsIndex >= 0 && nsIndex + 2 < parts.Length)
            body["metadata"]!["namespace"] ??= parts[nsIndex + 1];   // as the API server returns it
        Objects[path] = body;
        return this;
    }

    public StubKubernetesApi WithNamespace(string name) =>
        Put($"/api/v1/namespaces/{name}", $"apiVersion: v1\nkind: Namespace\nmetadata: {{ name: {name} }}");

    /// <summary>Apply requests that wrote (not dry-run), in order, as "kind name".</summary>
    public IEnumerable<Request> Writes => Requests.Where(r => r.Method is "PATCH" or "DELETE" && !r.PathAndQuery.Contains("dryRun=All", StringComparison.Ordinal));

    /// <summary>Plural names whose path is a collection (GET lists the stored objects under it).</summary>
    private static readonly HashSet<string> Collections = new(StringComparer.Ordinal)
    {
        "nodes", "namespaces", "events", "deployments", "pods", "statefulsets", "daemonsets", "jobs", "services", "ingresses",
        "configmaps", "secrets", "persistentvolumeclaims",
    };

    private const string NamespacesSegment = "/namespaces/";

    /// <summary>
    /// Default object behaviour: GET returns the stored object, or the list of stored objects for a collection path
    /// (all namespaces when the path has no namespace), or 404; DELETE removes it; PUT replaces it when the body's
    /// resourceVersion matches (409 otherwise); PATCH applies (apply-patch: answers the sent body with server fields
    /// added and stores it unless dry-run) or merges (merge / strategic-merge patch into the stored object).
    /// </summary>
    private (HttpStatusCode, string) Store(Request request, string path)
    {
        const string notFound = """{"kind":"Status","status":"Failure","reason":"NotFound","code":404}""";
        const string conflict = """{"kind":"Status","status":"Failure","reason":"Conflict","code":409,"message":"the object has been modified; please apply your changes to the latest version and try again"}""";
        switch (request.Method)
        {
            case "GET" when Objects.TryGetValue(path, out var obj):
                return (HttpStatusCode.OK, obj.ToJsonString());
            case "GET" when Collections.Contains(path[(path.LastIndexOf('/') + 1)..]):
                var items = new JsonArray();
                foreach (var (key, value) in Objects.OrderBy(o => o.Key, StringComparer.Ordinal))
                {
                    var parent = key[..key.LastIndexOf('/')];
                    if (parent == path || WithoutNamespace(parent) == path) items.Add(value.DeepClone());
                }
                return (HttpStatusCode.OK, new JsonObject { ["kind"] = "List", ["metadata"] = new JsonObject(), ["items"] = items }.ToJsonString());
            case "DELETE" when Objects.Remove(path):
                return (HttpStatusCode.OK, """{"kind":"Status","status":"Success"}""");
            case "PUT":
            {
                if (!Objects.TryGetValue(path, out var current)) return (HttpStatusCode.NotFound, notFound);
                var replaced = (JsonObject)JsonNode.Parse(request.Body!)!;
                var sent = (string?)replaced["metadata"]?["resourceVersion"];
                var version = (string?)current["metadata"]?["resourceVersion"] ?? "1";
                if (sent is not null && sent != version) return (HttpStatusCode.Conflict, conflict);
                replaced["metadata"]!["resourceVersion"] = (int.Parse(version, System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Objects[path] = replaced;
                return (HttpStatusCode.OK, replaced.ToJsonString());
            }
            case "PATCH" when request.ContentType is "application/merge-patch+json" or "application/strategic-merge-patch+json":
            {
                var target = path.EndsWith("/scale", StringComparison.Ordinal) ? path[..^"/scale".Length] : path;
                if (!Objects.TryGetValue(target, out var current)) return (HttpStatusCode.NotFound, notFound);
                Merge(current, (JsonObject)JsonNode.Parse(request.Body!)!);
                return (HttpStatusCode.OK, current.ToJsonString());
            }
            case "PATCH":
                Objects.TryGetValue(path, out var live);
                var result = (JsonObject)JsonNode.Parse(request.Body!)!;
                var metadata = (JsonObject)result["metadata"]!;
                metadata["uid"] = (string?)live?["metadata"]?["uid"] ?? "uid-" + (string?)metadata["name"];
                metadata["resourceVersion"] = "2";
                metadata["managedFields"] = new JsonArray(new JsonObject { ["manager"] = "timeops" });
                if (live?["status"] is { } status) result["status"] = status.DeepClone();
                if (StatusAfterApply.TryGetValue(path, out var after)) result["status"] = after.DeepClone();
                if (!request.PathAndQuery.Contains("dryRun=All", StringComparison.Ordinal)) Objects[path] = result;
                return (live is null ? HttpStatusCode.Created : HttpStatusCode.OK, result.ToJsonString());
            default:
                return (HttpStatusCode.NotFound, notFound);
        }
    }

    /// <summary><c>/api/v1/namespaces/ns/pods</c> → <c>/api/v1/pods</c>.</summary>
    private static string WithoutNamespace(string collection)
    {
        var at = collection.IndexOf(NamespacesSegment, StringComparison.Ordinal);
        if (at < 0) return collection;
        var rest = collection[(at + NamespacesSegment.Length)..];
        var slash = rest.IndexOf('/');
        return slash < 0 ? collection : collection[..at] + rest[slash..];
    }

    /// <summary>JSON merge patch (RFC 7386); good enough for strategic-merge patches of maps.</summary>
    private static void Merge(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch.ToList())
        {
            if (value is null) target.Remove(key);
            else if (value is JsonObject child && target[key] is JsonObject existing) Merge(existing, child);
            else target[key] = value.DeepClone();
        }
    }
}
