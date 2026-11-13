using TimeOps.Contracts.ClusterResources;
using TimeOps.Contracts.Monitoring;

namespace TimeOps.Application.Features.Monitoring;

/// <summary>Classifies a pod by its STATUS column (<c>ResourceSummaries.PodStatus</c>) and readiness.</summary>
public static class PodHealth
{
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Completed = "Completed";

    /// <summary>States a pod passes through while starting or stopping: not a failure.</summary>
    private static readonly HashSet<string> Transitional =
        new(StringComparer.Ordinal) { "Pending", "ContainerCreating", "PodInitializing", "Terminating" };

    private const string InitPrefix = "Init:";

    /// <summary>A pod restarting this often is reported even while running.</summary>
    public const int RestartWarning = 5;

    public static MonitoringHealth Of(PodSummary pod)
    {
        if (pod.Status is Succeeded or Completed) return MonitoringHealth.Healthy;
        if (pod.Status == Running) return pod.ReadyContainers >= pod.TotalContainers ? MonitoringHealth.Healthy : MonitoringHealth.Progressing;
        if (Transitional.Contains(pod.Status)) return MonitoringHealth.Progressing;
        // Init:0/2 is progress; Init:CrashLoopBackOff is a failure.
        if (pod.Status.StartsWith(InitPrefix, StringComparison.Ordinal) && pod.Status.Contains('/')) return MonitoringHealth.Progressing;
        return MonitoringHealth.Degraded;
    }

    /// <summary>The worst of several healths (Degraded &gt; Progressing &gt; Healthy).</summary>
    public static MonitoringHealth Worst(IEnumerable<MonitoringHealth> healths)
    {
        var all = healths.ToList();
        return all.Contains(MonitoringHealth.Degraded) ? MonitoringHealth.Degraded
            : all.Contains(MonitoringHealth.Progressing) ? MonitoringHealth.Progressing
            : MonitoringHealth.Healthy;
    }
}
