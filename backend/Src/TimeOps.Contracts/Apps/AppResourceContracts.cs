namespace TimeOps.Contracts.Apps;

/// <summary>Health of an application or of one of its objects, from best to worst.</summary>
public enum AppHealth
{
    Healthy,

    /// <summary>Paused Deployment, suspended CronJob.</summary>
    Suspended,

    /// <summary>Starting, rolling out, waiting for a load balancer.</summary>
    Progressing,

    /// <summary>The cluster no longer serves the object's kind.</summary>
    Unknown,

    /// <summary>In the application's inventory but not in the cluster; for the application: nothing deployed.</summary>
    Missing,

    /// <summary>Crash looping, image pull failing, failed Job, progress deadline exceeded.</summary>
    Degraded,
}

/// <summary>
/// One object of an application's live tree. No Secret or ConfigMap data and no env values: names and counts only.
/// </summary>
/// <param name="Uid">Null for a missing object (or an unknown kind).</param>
/// <param name="ParentUids">Owners in the tree (empty for the application's own objects).</param>
/// <param name="Managed">In the application's inventory (applied by TimeOps); false for children (ReplicaSets, Pods, …).</param>
/// <param name="ResourceKind">The cluster page slug of the kind (<c>pods</c>, <c>deployments</c>, …), so the UI can open the
/// object's sheet; null when the cluster pages do not show that kind.</param>
/// <param name="Ready">Ready / desired: containers of a Pod, replicas of a workload (<c>1/1</c>, <c>2/3</c>).</param>
/// <param name="Status">A Pod's status like <c>kubectl get pods</c> (<c>Running</c>, <c>CrashLoopBackOff</c>).</param>
/// <param name="Revision">Rollout revision of a Deployment or ReplicaSet (<c>deployment.kubernetes.io/revision</c>).</param>
/// <param name="Ports">Service ports (<c>80/TCP</c>, <c>80:30080/TCP</c>).</param>
/// <param name="Containers">A Pod's container names (<c>spec.containers</c>), for reading one container's logs; empty otherwise.</param>
/// <param name="InitContainers">A Pod's init container names (<c>spec.initContainers</c>); empty otherwise.</param>
public sealed record AppResourceNodeResponse(
    string? Uid,
    string ApiVersion,
    string Kind,
    string? Namespace,
    string Name,
    IReadOnlyList<string> ParentUids,
    bool Managed,
    string? ResourceKind,
    AppHealth Health,
    string? HealthMessage,
    DateTime? CreatedAt,
    string? Ready,
    string? Status,
    int? Restarts,
    string? Revision,
    IReadOnlyList<string> Images,
    string? ServiceType,
    IReadOnlyList<string> Ports,
    IReadOnlyList<string> Containers,
    IReadOnlyList<string> InitContainers);

/// <summary>An application's live objects and their children (read now, never stored).</summary>
/// <param name="Health">The worst health of the application's own objects; <c>missing</c> when nothing is deployed.</param>
/// <param name="Truncated">A namespace had more children than one list reads: some may be missing from the tree.</param>
public sealed record AppResourceTreeResponse(AppHealth Health, IReadOnlyList<AppResourceNodeResponse> Nodes, bool Truncated);
