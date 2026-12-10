using FluentResults;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>Networks of a Docker host over its SSH session (Docker API), with their owners and attached containers. Reads only.</summary>
public sealed class DockerNetworkService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    DockerHostSessions sessions) : IDockerNetworkService
{
    public async Task<Result<DockerHostNetworkListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var appsByProject = DockerOwnership.ByProject(await apps.ListOnHostAsync(workspaceId, dockerHostId, ct));
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var networks = await api.ListNetworksAsync(ct);
            return new DockerHostNetworkListResponse([.. networks.Select(n => new DockerHostNetworkResponse(n.Id, n.Name, n.Driver, n.Scope,
                n.Internal, n.CreatedAt, n.Subnets, DockerOwnership.NetworkManagedBy(n.Name, n.Labels, appsByProject),
                [.. n.Containers.Select(c => new DockerNetworkMemberResponse(c.Container, c.IpAddress))]))]);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }
}
