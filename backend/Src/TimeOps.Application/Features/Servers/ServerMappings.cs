using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using ContractStatus = TimeOps.Contracts.Servers.ServerStatus;
using DomainStatus = TimeOps.Domains.Entities.ServerStatus;
using DomainMetrics = TimeOps.Domains.Entities.ServerMetrics;

namespace TimeOps.Application.Features.Servers;

public static class ServerMappings
{
    public static AuthMethod ToAuthMethod(this Credential credential) =>
        credential.IsWorkspaceKey ? AuthMethod.WorkspaceKey : credential.Type.ToAuthMethod();

    public static AuthMethod ToAuthMethod(this CredentialType type) => type switch
    {
        CredentialType.UsernamePassword => AuthMethod.Password,
        CredentialType.SshKey => AuthMethod.SshKey,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static ContractStatus ToContract(this DomainStatus status) => status switch
    {
        DomainStatus.Unverified => ContractStatus.Unverified,
        DomainStatus.Ready => ContractStatus.Ready,
        DomainStatus.Warning => ContractStatus.Warning,
        DomainStatus.Unreachable => ContractStatus.Unreachable,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static DomainStatus ToDomain(this ContractStatus status) => status switch
    {
        ContractStatus.Unverified => DomainStatus.Unverified,
        ContractStatus.Ready => DomainStatus.Ready,
        ContractStatus.Warning => DomainStatus.Warning,
        ContractStatus.Unreachable => DomainStatus.Unreachable,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static ServerSummaryResponse ToSummary(this Server server, AuthMethod authMethod) =>
        new(server.Id, server.Name, server.Host, server.Port, server.Username, authMethod,
            server.Status.ToContract(), server.StatusReason, OsLabel(server.Facts), server.Facts?.Arch,
            server.LatestMetrics is { } m && server.LatestMetricsAt is { } at ? m.ToResponse(at) : null,
            server.LastConnectedAt, server.CreatedAt);

    public static ServerDetailResponse ToDetail(this Server server, Credential credential, IEnumerable<ServerMetricSample> history)
    {
        var s = server.ToSummary(credential.ToAuthMethod());
        return new ServerDetailResponse(
            s.Id, s.Name, s.Host, s.Port, s.Username, s.AuthMethod, s.Status, s.StatusReason, s.Os, s.Arch, s.Metrics,
            s.LastConnectedAt, s.CreatedAt,
            new CredentialSummaryResponse(credential.Id, credential.Name, credential.ToAuthMethod(), credential.KeyAlgorithm, credential.KeyFingerprint),
            new TrustedHostKeyResponse(server.HostKeyAlgorithm, server.HostKeyFingerprint, server.HostKeyTrustedAt),
            server.Facts is { } f && server.FactsGatheredAt is { } gatheredAt ? f.ToResponse(gatheredAt) : null,
            history.Select(sample => sample.ToMetrics().ToResponse(sample.SampledAt)).ToList());
    }

    public static ServerMetricsResponse ToResponse(this DomainMetrics m, DateTime sampledAt) =>
        new(sampledAt, m.CpuPercent, m.Load1, m.Load5, m.Load15, m.MemoryUsedBytes, m.MemoryTotalBytes,
            m.DiskUsedBytes, m.DiskTotalBytes, m.UptimeSeconds,
            (m.Filesystems ?? []).Select(f => new FilesystemResponse(f.MountPoint, f.Device, f.FsType, f.TotalBytes, f.UsedBytes)).ToList());

    public static ServerFactsResponse ToResponse(this ServerFacts f, DateTime gatheredAt) =>
        new(f.Hostname, f.Os, f.OsVersion, f.Kernel, f.Arch, f.CpuModel, f.CpuCores, f.MemoryTotalBytes,
            f.DiskTotalBytes, f.K3sVersion, f.DockerVersion,
            (f.Disks ?? []).Select(d => new DiskResponse(d.Name, d.SizeBytes, d.Kind, d.Model, d.MountPoint, d.FsType,
                d.Partitions.Select(p => new PartitionResponse(p.Name, p.SizeBytes, p.MountPoint, p.FsType)).ToList())).ToList(),
            gatheredAt);

    /// <summary>"Ubuntu 24.04"; null before the first facts.</summary>
    public static string? OsLabel(ServerFacts? facts) =>
        facts is null ? null : string.IsNullOrEmpty(facts.OsVersion) ? facts.Os : $"{facts.Os} {facts.OsVersion}";
}
