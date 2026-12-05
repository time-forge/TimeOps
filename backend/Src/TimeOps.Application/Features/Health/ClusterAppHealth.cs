using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.Apps;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Health;

/// <summary>
/// Classifies a cluster application's check (the result of <c>IAppResourceService.GetTreeAsync</c>) into a health report
/// (spec table "Cluster classification"). Pure: the resource service calls it after its own work.
/// </summary>
public static class ClusterAppHealth
{
    public const string PodKind = "Pod";
    private const char Separator = '/';
    private const string MessageSeparator = ": ";
    private const string NotDeployedMessage = "Nothing deployed yet.";
    private const string MissingMessage = "Applied objects are missing in the cluster.";

    /// <summary>A tree read: a degraded Pod (managed or child) wins over the tree's own health.</summary>
    public static AppHealthReport FromTree(Guid workspaceId, Guid appId, Guid clusterId, string ns, AppResourceTreeResponse tree)
    {
        if (tree.Health == AppHealth.Missing && tree.Nodes.Count == 0)
            return Report(workspaceId, appId, clusterId, ns, AppHealthState.NotDeployed, AppHealthReason.NotDeployed, NotDeployedMessage, []);

        var failingPods = tree.Nodes.Where(n => n.Kind == PodKind && n.Health == AppHealth.Degraded).ToList();
        if (failingPods.Count > 0)
            return Report(workspaceId, appId, clusterId, ns, AppHealthState.Degraded, AppHealthReason.PodFailing, Worst(failingPods), failingPods);

        var managed = tree.Nodes.Where(n => n.Managed).ToList();
        return tree.Health switch
        {
            AppHealth.Healthy => Report(workspaceId, appId, clusterId, ns, AppHealthState.Healthy, AppHealthReason.Ok, null, []),
            AppHealth.Progressing => Report(workspaceId, appId, clusterId, ns, AppHealthState.Progressing, AppHealthReason.Progressing,
                Worst(managed.Where(n => n.Health == AppHealth.Progressing)), []),
            AppHealth.Suspended => Report(workspaceId, appId, clusterId, ns, AppHealthState.Suspended, AppHealthReason.Suspended, null, []),
            AppHealth.Degraded => Degraded(workspaceId, appId, clusterId, ns, managed.Where(n => n.Health == AppHealth.Degraded).ToList()),
            AppHealth.Missing => Report(workspaceId, appId, clusterId, ns, AppHealthState.Missing, AppHealthReason.ObjectMissing, MissingMessage,
                managed.Where(n => n.Health == AppHealth.Missing).ToList()),
            _ => Report(workspaceId, appId, clusterId, ns, AppHealthState.Unknown, AppHealthReason.CheckFailed,
                Worst(managed.Where(n => n.Health == AppHealth.Unknown)), managed.Where(n => n.Health == AppHealth.Unknown).ToList()),
        };
    }

    /// <summary>
    /// A failed check: unreachable / forbidden clusters by error code, anything else <c>check_failed</c>. Null when the
    /// application itself is gone (its record should be removed).
    /// </summary>
    public static AppHealthReport? FromError(Guid workspaceId, Guid appId, Guid? clusterId, string? ns, AppError error) =>
        error.Code switch
        {
            Apps.AppErrors.Codes.NotFound => null,
            ClusterErrors.Codes.Unreachable or ClusterErrors.Codes.KubeconfigUnreadable =>
                Report(workspaceId, appId, clusterId, ns, AppHealthState.Unknown, AppHealthReason.ClusterUnreachable, error.Message, []),
            ClusterResourceErrors.Codes.Forbidden =>
                Report(workspaceId, appId, clusterId, ns, AppHealthState.Unknown, AppHealthReason.Forbidden, error.Message, []),
            _ => Report(workspaceId, appId, clusterId, ns, AppHealthState.Unknown, AppHealthReason.CheckFailed, error.Message, []),
        };

    private static AppHealthReport Degraded(Guid workspaceId, Guid appId, Guid clusterId, string ns, IReadOnlyList<AppResourceNodeResponse> failing) =>
        Report(workspaceId, appId, clusterId, ns, AppHealthState.Degraded, AppHealthReason.ObjectFailing, Worst(failing), failing);

    private static AppHealthReport Report(Guid workspaceId, Guid appId, Guid? clusterId, string? ns, AppHealthState state, AppHealthReason reason,
        string? message, IReadOnlyList<AppResourceNodeResponse> objects) =>
        AppHealthReport.Create(AppHealthKind.ClusterApplication, workspaceId, appId, state, reason, message, clusterId, ns, objects.Select(Describe));

    /// <summary>The first object's message, prefixed with the object: "Pod/web-1: CrashLoopBackOff".</summary>
    private static string? Worst(IEnumerable<AppResourceNodeResponse> nodes) =>
        nodes.FirstOrDefault() is { } node ? $"{node.Kind}{Separator}{node.Name}{(node.HealthMessage is { } m ? MessageSeparator + m : "")}" : null;

    private static string Describe(AppResourceNodeResponse node) =>
        $"{node.Kind}{Separator}{(node.Namespace is { } ns ? ns + Separator : "")}{node.Name}{(node.HealthMessage is { } m ? MessageSeparator + m : "")}";
}
