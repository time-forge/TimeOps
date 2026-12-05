namespace TimeOps.Contracts.Health;

/// <summary>Which kind of application (serialized <c>cluster_application</c> | <c>docker_application</c>).</summary>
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
/// Names only: where the application runs (a cluster and namespace, or a Docker host) and up to 10 failing / missing
/// objects (<c>Kind/namespace/name: message</c>, or <c>service (container): state</c>).
/// </summary>
public sealed record AppHealthMetadata(Guid? ClusterId, string? Namespace, IReadOnlyList<string> Objects, Guid? DockerHostId = null);

/// <summary>The last health check of one application (spec 2026-12-05-app-health-monitoring-design).</summary>
/// <param name="ChangedAt">When <paramref name="State"/> last changed.</param>
/// <param name="ConsecutiveFailures">Checks in a row that were not fine (degraded, missing, unknown).</param>
public sealed record AppHealthResponse(
    AppHealthKind Kind,
    Guid AppId,
    AppHealthState State,
    AppHealthReason Reason,
    string? Message,
    AppHealthMetadata? Metadata,
    DateTime CheckedAt,
    DateTime ChangedAt,
    int ConsecutiveFailures);

/// <summary>
/// <c>GET …/app-health</c>: <paramref name="Kind"/> as the Api writes it (<c>cluster_application</c>), null = every kind;
/// <paramref name="AppIds"/> null or empty = every application of the workspace.
/// </summary>
public sealed record AppHealthListRequest(string? Kind, IReadOnlyList<Guid>? AppIds)
{
    public const int MaxAppIds = 200;

    private const string Underscore = "_";

    public AppHealthKind? ParsedKind =>
        Kind is null
            ? null
            : Enum.GetValues<AppHealthKind>().Cast<AppHealthKind?>()
                .FirstOrDefault(k => string.Equals(k.ToString(), Kind.Replace(Underscore, ""), StringComparison.OrdinalIgnoreCase));
}
