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

    private int _manyNext;

    /// <summary>The next chart render returns <paramref name="count"/> ConfigMaps (inventory size limits).</summary>
    public void ManyNext(int count) => _manyNext = count;

    public async Task<RenderResult> RenderAsync(RenderRequest request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        if (_holds.TryDequeue(out var hold))
        {
            hold.Reached.TrySetResult();
            await hold.Release.WaitAsync(ct);
        }
        if (_failures.TryDequeue(out var failure)) throw new RenderException(failure);
        if (request.Source == ChartSourceType.Yaml) return RawYamlRenderer.Render(request.Yaml!);
        if (Interlocked.Exchange(ref _manyNext, 0) is > 0 and var many)
            return new RenderResult([.. Enumerable.Range(0, many).SelectMany(i => ManifestParser.Parse(
                $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: {request.ReleaseName}-config-with-a-long-name-{i:D5} }}"))]);
        return new RenderResult(ManifestParser.Parse($$"""
            apiVersion: v1
            kind: ConfigMap
            metadata: { name: {{request.ReleaseName}} }
            data: { version: "{{request.Version}}" }
            """), "v4.3.1");
    }
}
