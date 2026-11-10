using FluentResults;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;

namespace TimeOps.Application.Features.Servers;

/// <summary>Server CRUD. Create/update connect over SSH and require the host key the user trusted.</summary>
public interface IServerService
{
    /// <summary>Name order, one page, filtered (validates the query).</summary>
    Task<Result<PagedResponse<ServerSummaryResponse>>> ListAsync(Guid workspaceId, ServerListRequest request, CancellationToken ct);

    Task<Result<ServerDetailResponse>> GetAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    Task<Result<ServerDetailResponse>> CreateAsync(Guid workspaceId, CreateServerRequest request, CancellationToken ct);

    Task<Result<ServerDetailResponse>> UpdateAsync(Guid workspaceId, Guid serverId, UpdateServerRequest request, CancellationToken ct);

    /// <summary>Also deletes the server's credential when no other server uses it (named or private).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>All or nothing: an id that is not a server of this workspace deletes nothing (404). Credentials as in
    /// <see cref="DeleteAsync"/>, counting only servers that remain.</summary>
    Task<Result> DeleteManyAsync(Guid workspaceId, DeleteServersRequest request, CancellationToken ct);
}

/// <summary>"Test connection" from the Add/Edit dialog: never saves anything.</summary>
public interface IServerConnectionService
{
    Task<Result<TestConnectionResponse>> TestAsync(Guid workspaceId, TestConnectionRequest request, CancellationToken ct);
}

/// <summary>Scheduled sampling (monitoring worker).</summary>
public interface IServerMonitoringService
{
    /// <summary>Connects with the pinned host key, records a metrics sample or the failure. Never throws for SSH problems.</summary>
    Task SampleAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>Deletes samples older than the retention window; returns how many.</summary>
    Task<int> PruneAsync(CancellationToken ct);
}
