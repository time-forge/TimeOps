using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum DockerHostKind
{
    /// <summary>One server running the Docker daemon (<c>docker compose</c>).</summary>
    Standalone,
}

/// <summary>
/// A deploy target for Docker applications: a TimeOps server running Docker (the counterpart of a <see cref="Cluster"/>).
/// Reached over the server's SSH session; nothing is installed on it by TimeOps (agentless). Versions come from the last
/// check.
/// </summary>
public sealed class DockerHost : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int VersionMaxLength = 100;
    public const int CheckErrorMaxLength = 1000;

    public DockerHost(Guid workspaceId, string name, Guid serverId, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (serverId == Guid.Empty) throw new ArgumentException("Server id is required.", nameof(serverId));
        WorkspaceId = workspaceId;
        ServerId = serverId;
        Kind = DockerHostKind.Standalone;
        Rename(name);
    }

    private DockerHost()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    public Guid ServerId { get; private set; }

    public DockerHostKind Kind { get; private set; }

    public string? DockerVersion { get; private set; }

    public string? ComposeVersion { get; private set; }

    /// <summary>The login user reaches the daemon only through <c>sudo -n</c> (not in the <c>docker</c> group).</summary>
    public bool UsesSudo { get; private set; }

    public DateTime? CheckedAt { get; private set; }

    /// <summary>Why the last check failed; null when it succeeded (or none ran).</summary>
    public string? CheckError { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        Name = trimmed;
    }

    public void RecordCheck(string dockerVersion, string composeVersion, bool usesSudo, DateTime now)
    {
        DockerVersion = Bound(dockerVersion, VersionMaxLength);
        ComposeVersion = Bound(composeVersion, VersionMaxLength);
        UsesSudo = usesSudo;
        CheckedAt = now;
        CheckError = null;
    }

    /// <summary>Keeps the versions of the last successful check.</summary>
    public void RecordCheckFailed(string error, DateTime now)
    {
        CheckedAt = now;
        CheckError = Bound(error, CheckErrorMaxLength);
    }

    private static string Bound(string value, int max) => value.Length <= max ? value : value[..max];
}
