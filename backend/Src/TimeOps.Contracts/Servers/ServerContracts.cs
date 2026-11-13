using System.Text.Json.Serialization;
using TimeOps.Contracts.Common;

namespace TimeOps.Contracts.Servers;

// Enums travel as snake_case strings ("ssh_key", "host_key_changed"): Api JSON options.

public enum ServerStatus
{
    Unverified,
    Ready,
    Warning,
    Unreachable,
}

public enum AuthMethod
{
    Password,
    SshKey,
    /// <summary>The workspace's generated key ("TimeOps key").</summary>
    WorkspaceKey,
}

public enum ConnectionFailure
{
    Unreachable,
    Timeout,
    AuthFailed,
    HostKeyChanged,
    UnsupportedOs,
}

/// <summary>How to log in; the JSON field <c>method</c> picks the shape (<c>password</c> | <c>ssh_key</c> | <c>workspace_key</c> | <c>credential</c>).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "method")]
[JsonDerivedType(typeof(PasswordServerAuth), "password")]
[JsonDerivedType(typeof(SshKeyServerAuth), "ssh_key")]
[JsonDerivedType(typeof(WorkspaceKeyServerAuth), "workspace_key")]
[JsonDerivedType(typeof(SavedCredentialServerAuth), "credential")]
public abstract record ServerAuth;

/// <summary>Use a credential of the workspace library (kind ssh_key or username_password).</summary>
public sealed record SavedCredentialServerAuth(Guid CredentialId) : ServerAuth;

/// <summary>Use the workspace's generated key (its public key must be in the server's authorized_keys).</summary>
public sealed record WorkspaceKeyServerAuth : ServerAuth;

/// <summary>
/// The workspace's "TimeOps key": install <see cref="PublicKey"/> on a server (run <see cref="InstallCommand"/> there),
/// then add the server with <c>auth: { method: "workspace_key" }</c>. The private key is never returned.
/// </summary>
public sealed record WorkspaceSshKeyResponse(string Algorithm, string Fingerprint, string PublicKey, string InstallCommand);

public sealed record PasswordServerAuth(string Password) : ServerAuth;

public sealed record SshKeyServerAuth(string PrivateKey, string? Passphrase) : ServerAuth;

public sealed record HostKeyResponse(string Algorithm, string Fingerprint);

public sealed record TrustedHostKeyResponse(string Algorithm, string Fingerprint, DateTime TrustedAt);

public sealed record PartitionResponse(string Name, long SizeBytes, string? MountPoint, string? FsType);

/// <summary>A block device from <c>/sys/block</c>, mounted or not. <see cref="Kind"/>: "ssd" | "hdd" | "unknown".</summary>
public sealed record DiskResponse(
    string Name,
    long SizeBytes,
    string Kind,
    string? Model,
    string? MountPoint,
    string? FsType,
    IReadOnlyList<PartitionResponse> Partitions);

/// <summary>Usage of one mounted filesystem (real ones only: no tmpfs, overlay except "/", loop devices).</summary>
public sealed record FilesystemResponse(string MountPoint, string Device, string FsType, long TotalBytes, long UsedBytes);

public sealed record ServerFactsResponse(
    string Hostname,
    string Os,
    string OsVersion,
    string Kernel,
    string Arch,
    string CpuModel,
    int CpuCores,
    long MemoryTotalBytes,
    long DiskTotalBytes,
    string? K3sVersion,
    string? DockerVersion,
    IReadOnlyList<DiskResponse> Disks,
    DateTime GatheredAt);

public sealed record ServerMetricsResponse(
    DateTime SampledAt,
    double CpuPercent,
    double Load1,
    double Load5,
    double Load15,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskUsedBytes,
    long DiskTotalBytes,
    long UptimeSeconds,
    IReadOnlyList<FilesystemResponse> Filesystems);

/// <summary>Row of the server list. <see cref="Metrics"/> is null until the first sample.</summary>
public sealed record ServerSummaryResponse(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    AuthMethod AuthMethod,
    ServerStatus Status,
    string? StatusReason,
    string? Os,
    string? Arch,
    ServerMetricsResponse? Metrics,
    DateTime? LastConnectedAt,
    DateTime CreatedAt);

/// <summary>Secrets are never returned; an SSH key is described by its algorithm and fingerprint.</summary>
public sealed record CredentialSummaryResponse(
    Guid Id,
    string? Name,
    AuthMethod AuthMethod,
    string? KeyAlgorithm,
    string? KeyFingerprint);

public sealed record ServerDetailResponse(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    AuthMethod AuthMethod,
    ServerStatus Status,
    string? StatusReason,
    string? Os,
    string? Arch,
    ServerMetricsResponse? Metrics,
    DateTime? LastConnectedAt,
    DateTime CreatedAt,
    CredentialSummaryResponse Credential,
    TrustedHostKeyResponse HostKey,
    ServerFactsResponse? Facts,
    IReadOnlyList<ServerMetricsResponse> MetricsHistory);

/// <summary>
/// <see cref="Auth"/> null = use the stored credential of <see cref="ServerId"/> ("keep current credential"): only
/// for the same host and port, and only with the pinned host key (otherwise <c>host_key_changed</c>, the secret is
/// not sent).
/// </summary>
public sealed record TestConnectionRequest(Guid? ServerId, string Host, int Port, string Username, ServerAuth? Auth);

/// <summary>
/// Always HTTP 200: a failed test is a result shown inline. Failure fields are set only when <see cref="Ok"/> is
/// false. <see cref="HostKeyChanged"/>: ok, but the existing server (same host and port) now presents another key
/// than the pinned one; only a newly entered credential gets this far (a stored one is never sent to a new key).
/// </summary>
public sealed record TestConnectionResponse(
    bool Ok,
    ConnectionFailure? Failure,
    string? Message,
    HostKeyResponse? HostKey,
    ServerFactsResponse? Facts,
    int? LatencyMs,
    bool HostKeyChanged);

public sealed record CreateServerRequest(
    string Name,
    string Host,
    int Port,
    string Username,
    ServerAuth Auth,
    string? CredentialName,
    string TrustedHostKeyFingerprint);

/// <summary><see cref="Auth"/> null keeps the current credential.</summary>
public sealed record UpdateServerRequest(
    string Name,
    string Host,
    int Port,
    string Username,
    ServerAuth? Auth,
    string TrustedHostKeyFingerprint);

public sealed record UiSettingsResponse(int ServerMetricsRefreshSeconds);

/// <summary>Deletes several servers at once: all of them or none (an unknown id deletes nothing). Duplicates are ignored.</summary>
public sealed record DeleteServersRequest(IReadOnlyList<Guid> Ids)
{
    public const int MaxIds = 100;
}

/// <summary>
/// Servers list query (<c>GET …/servers?page=&amp;pageSize=&amp;status=&amp;search=</c>), in name order.
/// <see cref="Status"/> is a <see cref="ServerStatus"/> name (<c>ready</c>; case-insensitive). <see cref="Search"/> matches the
/// name or host, case-insensitively. <see cref="SortBy"/> is a field of the response (<c>createdAt</c>); default <c>name</c>.
/// </summary>
public sealed record ServerListRequest(int? Page, int? PageSize, string? Status, string? Search, string? SortBy = null,
    bool? SortDesc = null)
{

    /// <summary>The status filter, or null when absent or not a status name.</summary>
    public ServerStatus? ParsedStatus => Paging.ParseName<ServerStatus>(Status);
}
