using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>Which kind of application a health record belongs to (its <see cref="AppHealthRecord.AppId"/> is in that table).</summary>
public enum AppHealthKind
{
    ClusterApplication,
    DockerApplication,
}

public enum AppHealthState
{
    Healthy,
    Progressing,
    Suspended,
    Degraded,
    Missing,
    NotDeployed,
    /// <summary>Docker application: deployed, but no container runs.</summary>
    Stopped,
    Unknown,
}

public enum AppHealthReason
{
    Ok,
    Progressing,
    Suspended,
    PodFailing,
    ObjectFailing,
    ObjectMissing,
    NotDeployed,
    ClusterUnreachable,
    Forbidden,
    CheckFailed,
    ContainerFailing,
    ContainersStopped,
    HostUnreachable,
}

/// <summary>
/// The last health check of one application, any kind (spec 2026-12-05-app-health-monitoring-design): one row per
/// (workspace, kind, app). Written by every check (background worker, page, Refresh); <see cref="AppId"/> has no foreign
/// key (it points into the table <see cref="Kind"/> names): deleting an application removes its row in the service.
/// </summary>
public sealed class AppHealthRecord : AggregateRoot
{
    public const int MessageMaxLength = 1000;
    public const int MetadataJsonMaxLength = 4000;
    /// <summary>Failing / missing objects kept in the metadata.</summary>
    public const int MaxMetadataObjects = 10;
    public const int ObjectTextMaxLength = 300;

    public AppHealthRecord(Guid workspaceId, AppHealthKind kind, Guid appId, DateTime now) : base(createdBy: null, createdAt: now)
    {
        WorkspaceId = workspaceId;
        Kind = kind;
        AppId = appId;
        ChangedAt = now;
        CheckedAt = now;
    }

    private AppHealthRecord()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public AppHealthKind Kind { get; private set; }

    public Guid AppId { get; private set; }

    public AppHealthState State { get; private set; } = AppHealthState.Unknown;

    public AppHealthReason Reason { get; private set; } = AppHealthReason.CheckFailed;

    /// <summary>One line for people; never a secret value. At most <see cref="MessageMaxLength"/>.</summary>
    public string? Message { get; private set; }

    /// <summary>Names only (cluster, namespace, failing objects). At most <see cref="MetadataJsonMaxLength"/>.</summary>
    public string? MetadataJson { get; private set; }

    public DateTime CheckedAt { get; private set; }

    /// <summary>When <see cref="State"/> last changed.</summary>
    public DateTime ChangedAt { get; private set; }

    /// <summary>Checks in a row that were not fine (degraded, missing, stopped, unknown); 0 after a fine one.</summary>
    public int ConsecutiveFailures { get; private set; }

    /// <summary>Records a check; returns whether the state changed. Values must already respect the max lengths.</summary>
    public bool Record(AppHealthState state, AppHealthReason reason, string? message, string? metadataJson, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(message?.Length ?? 0, MessageMaxLength, nameof(message));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(metadataJson?.Length ?? 0, MetadataJsonMaxLength, nameof(metadataJson));
        var changed = state != State;
        State = state;
        Reason = reason;
        Message = message;
        MetadataJson = metadataJson;
        CheckedAt = now;
        if (changed) ChangedAt = now;
        ConsecutiveFailures = state is AppHealthState.Degraded or AppHealthState.Missing or AppHealthState.Stopped or AppHealthState.Unknown
            ? ConsecutiveFailures + 1
            : 0;
        return changed;
    }
}
