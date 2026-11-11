using System.Collections.Concurrent;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Rendering;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// No helm: YAML sources render for real (<see cref="RawYamlRenderer"/>); chart sources render a ConfigMap named after
/// the release (data: chart version). Tests can hold the next render, or make it fail.
/// </summary>
public sealed class FakeManifestRenderer : IManifestRenderer
{
    private readonly ConcurrentQueue<(TaskCompletionSource Reached, Task Release)> _holds = new();
    private readonly ConcurrentQueue<string> _failures = new();

    /// <summary>Every request received (values included: tests assert they never reach logs).</summary>
    public ConcurrentQueue<RenderRequest> Requests { get; } = new();

    /// <summary>The next render waits for <paramref name="release"/> (or cancellation); the result completes when it started waiting.</summary>
    public Task HoldNext(Task release)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _holds.Enqueue((reached, release));
        return reached.Task;
    }

    public void FailNext(string message) => _failures.Enqueue(message);

    private readonly ConcurrentQueue<Exception> _crashes = new();

    /// <summary>The next render throws <paramref name="error"/> (not a <see cref="RenderException"/>: an unexpected failure).</summary>
    public void ThrowNext(Exception error) => _crashes.Enqueue(error);

    private int _manyNext;

    /// <summary>The next chart render returns <paramref name="count"/> ConfigMaps (inventory size limits).</summary>
    public void ManyNext(int count) => _manyNext = count;

    public const string RenderSecretKey = "renderSecret";
    public const string RenderConfigMapKey = "renderConfigMap";
    public const string ChartSecretName = "chart-secret";
    public const string ChartConfigMapName = "chart-config";

    private static string? ValueOf(string? valuesYaml, string key)
    {
        if (string.IsNullOrWhiteSpace(valuesYaml)) return null;
        var stream = new YamlDotNet.RepresentationModel.YamlStream();
        stream.Load(new StringReader(valuesYaml));
        return stream.Documents.Count > 0 && stream.Documents[0].RootNode is YamlDotNet.RepresentationModel.YamlMappingNode map
               && map.Children.TryGetValue(new YamlDotNet.RepresentationModel.YamlScalarNode(key), out var node)
            ? (node as YamlDotNet.RepresentationModel.YamlScalarNode)?.Value
            : null;
    }

    private static Manifest Object(string apiVersion, string kind, string name, System.Text.Json.Nodes.JsonObject fields)
    {
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["apiVersion"] = apiVersion, ["kind"] = kind, ["metadata"] = new System.Text.Json.Nodes.JsonObject { ["name"] = name },
        };
        foreach (var (key, value) in fields.ToList())
        {
            fields.Remove(key);
            body[key] = value;
        }
        return new Manifest(apiVersion, kind, name, null, body, null);
    }

    public async Task<RenderResult> RenderAsync(RenderRequest request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        if (_holds.TryDequeue(out var hold))
        {
            hold.Reached.TrySetResult();
            await hold.Release.WaitAsync(ct);
        }
        if (_failures.TryDequeue(out var failure)) throw new RenderException(failure);
        if (_crashes.TryDequeue(out var crash)) throw crash;
        if (request.Source == ChartSourceType.Yaml) return RawYamlRenderer.Render(request.Yaml!);
        if (Interlocked.Exchange(ref _manyNext, 0) is > 0 and var many)
            return new RenderResult([.. Enumerable.Range(0, many).SelectMany(i => ManifestParser.Parse(
                $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: {request.ReleaseName}-config-with-a-long-name-{i:D5} }}"))]);
        var manifests = ManifestParser.Parse($$"""
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: {{request.ReleaseName}} }
            data: { version: "{{request.Version}}" }
            """).ToList();
        // Like a chart template: values renderSecret / renderConfigMap are rendered into a Secret / a ConfigMap.
        if (ValueOf(request.ValuesYaml, RenderSecretKey) is { } secret)
            manifests.Add(Object("v1", "Secret", ChartSecretName, new System.Text.Json.Nodes.JsonObject { ["stringData"] = new System.Text.Json.Nodes.JsonObject { ["password"] = secret } }));
        if (ValueOf(request.ValuesYaml, RenderConfigMapKey) is { } config)
            manifests.Add(Object("v1", "ConfigMap", ChartConfigMapName, new System.Text.Json.Nodes.JsonObject { ["data"] = new System.Text.Json.Nodes.JsonObject { ["v"] = config } }));
        return new RenderResult(manifests, "v4.3.1");
    }
}
