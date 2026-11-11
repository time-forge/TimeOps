using System.Globalization;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Discovery;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Health;

/// <summary>Polls applied objects until all are healthy, one is degraded, or the timeout passes. Logs only changes.</summary>
public sealed class HealthWaiter(TimeProvider time, TimeSpan pollInterval)
{
    /// <returns>Null when healthy; otherwise the error ("Deployment apps/web: 1/3 ready after 30s").</returns>
    public async Task<string?> WaitAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, TimeSpan timeout,
        IApplyReporter reporter, CancellationToken ct)
    {
        var pending = new List<(string Display, string Path)>();
        foreach (var m in manifests.Where(m => HealthChecks.HasCheck(m.Group, m.Kind)))
        {
            var resource = await session.Discovery.ResolveAsync(m.ApiVersion, m.Kind, ct).ConfigureAwait(false);
            pending.Add((KnownKinds.Display(m.Kind, m.Namespace, m.Name), KubeRest.ObjectPath(resource, m.Namespace, m.Name)));
        }

        var deadline = time.GetUtcNow() + timeout;
        var lastDetail = new Dictionary<string, string>(StringComparer.Ordinal);
        while (true)
        {
            string? waitingFor = null;
            foreach (var item in pending.ToList())
            {
                var live = await session.Rest.GetAsync(item.Path, ct).ConfigureAwait(false);
                var (health, detail) = live is null ? (Health.Progressing, "not found") : HealthChecks.Evaluate(live);
                if (health == Health.Healthy)
                {
                    pending.Remove(item);
                    continue;
                }
                if (health == Health.Degraded) return $"{item.Display}: {detail}";
                if (!lastDetail.TryGetValue(item.Display, out var previous) || previous != detail)
                {
                    lastDetail[item.Display] = detail;
                    reporter.Line($"{item.Display}: {detail}");
                }
                waitingFor ??= $"{item.Display}: {detail}";
            }
            if (waitingFor is null) return null;
            if (time.GetUtcNow() >= deadline)
                return $"{waitingFor} after {timeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)}s";
            await Task.Delay(pollInterval, time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Polls until every path answers 404.</summary>
    public async Task<string?> WaitGoneAsync(IClusterSession session, IReadOnlyList<(string Display, string Path)> objects, TimeSpan timeout,
        CancellationToken ct)
    {
        var deadline = time.GetUtcNow() + timeout;
        var pending = objects.ToList();
        while (true)
        {
            foreach (var item in pending.ToList())
                if (await session.Rest.GetAsync(item.Path, ct).ConfigureAwait(false) is null)
                    pending.Remove(item);
            if (pending.Count == 0) return null;
            if (time.GetUtcNow() >= deadline)
                return $"{pending[0].Display}: still present after {timeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)}s";
            await Task.Delay(pollInterval, time, ct).ConfigureAwait(false);
        }
    }
}
