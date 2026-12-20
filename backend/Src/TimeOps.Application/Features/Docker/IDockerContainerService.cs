using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The containers of a Docker host, independent of Docker applications (any container the daemon runs), like the
/// cluster pages for pods. Read on demand; nothing is stored. Images and volumes have their own services.
/// </summary>
public interface IDockerContainerService
{
    /// <summary>Every container of the host (running or not), with who owns it.</summary>
    Task<Result<DockerHostContainerListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>One container in detail, with who owns it; never its environment, command or health-check output.</summary>
    Task<Result<DockerContainerDetailResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, GetDockerContainerRequest request, CancellationToken ct);

    /// <summary>
    /// Starts, stops or restarts the containers, one by one in the order given; audited per container. Refused for
    /// TimeOps' own container and for a container of an application with an active run (nothing is done then).
    /// </summary>
    Task<Result> ActAsync(Guid workspaceId, Guid dockerHostId, DockerContainerActionRequest request, CancellationToken ct);

    /// <summary>Removes a container (running or not; its named volumes stay); audited. Same refusals as <see cref="ActAsync"/>.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerContainerRequest request, CancellationToken ct);

    /// <summary>
    /// CPU and memory of the containers (running ones; a container gone is left out). One read per host and container set
    /// per <see cref="DockerContainerKey.StatsTtl"/> (<c>ICacheService</c>): a display cache, it decides nothing.
    /// </summary>
    Task<Result<IReadOnlyList<DockerContainerStatsResponse>>> GetStatsAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<DockerContainerKey> containers, CancellationToken ct);

    /// <summary>The last lines of a container's log; shown only, never logged or stored by TimeOps.</summary>
    Task<Result<DockerContainerLogResponse>> GetLogsAsync(Guid workspaceId, Guid dockerHostId, DockerContainerLogRequest request,
        CancellationToken ct);
}

/// <summary>A container to read: its name, and its id when the snapshot has it (snapshots before 2026-12-20 do not).</summary>
public sealed record DockerContainerKey(string Name, string? Id)
{
    /// <summary>How long a container's stats are reused (spec decision 9).</summary>
    public static readonly TimeSpan StatsTtl = TimeSpan.FromSeconds(15);

    private const string StatsKeyPrefix = "docker-stats:";
    private const char KeySeparator = '\n';

    /// <summary>The cache key: the id when known, else the name.</summary>
    public string CacheKey => Id ?? Name;

    /// <summary>
    /// One cache entry per host and set of containers (order ignored): the host part stays readable, the set is hashed so
    /// the key stays short with many containers.
    /// </summary>
    public static string StatsCacheKey(Guid dockerHostId, IEnumerable<DockerContainerKey> containers)
    {
        var set = string.Join(KeySeparator, containers.Select(c => c.CacheKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(set)));
        return $"{StatsKeyPrefix}{dockerHostId:N}:{hash}";
    }
}
