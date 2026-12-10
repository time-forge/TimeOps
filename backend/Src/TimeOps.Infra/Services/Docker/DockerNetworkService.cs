using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Networks of a Docker host over its SSH session (Docker API): list with owners, attached containers and the address
/// pools' use; delete one or every unused one. Unused = no container attached (running or stopped) and not protected
/// (<see cref="DockerOwnership.IsProtectedNetwork"/>). Nothing is deleted while an application run is active on the host.
/// </summary>
public sealed class DockerNetworkService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    DockerHostSessions sessions,
    IValidator<DeleteDockerNetworkRequest> deleteValidator,
    IAuditService audit) : IDockerNetworkService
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
            DockerAddressPoolsResponse? pools = null;
            try
            {
                var usage = DockerAddressPools.Usage(await api.AddressPoolsAsync(ct), networks.Select(n => n.Subnets));
                pools = new DockerAddressPoolsResponse(usage.Configured, usage.Subnets, usage.Used);
            }
            catch (DockerCommandException)
            {
                // The pools are a hint: an unreadable daemon info never hides the list.
            }
            return new DockerHostNetworkListResponse([.. networks.Select(n =>
            {
                var isProtected = DockerOwnership.IsProtectedNetwork(n.Name, n.Labels);
                return new DockerHostNetworkResponse(n.Id, n.Name, n.Driver, n.Scope, n.Internal, n.CreatedAt, n.Subnets,
                    DockerOwnership.NetworkManagedBy(n.Name, n.Labels, appsByProject),
                    [.. n.Containers.Select(c => new DockerNetworkMemberResponse(c.Container, c.IpAddress))],
                    Unused: !isProtected && n.Containers.Count == 0, Protected: isProtected);
            })], pools);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerNetworkRequest request, CancellationToken ct)
    {
        var validation = await deleteValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        if (await apps.FindActiveRunOnHostAsync(workspaceId, dockerHostId, ct) is { } active)
            return DockerAppErrors.HostBusy(active.AppName, active.Mode.ToString().ToLowerInvariant());
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            // By the full id or a prefix of it (the page may show a short one), as Docker accepts.
            var network = (await api.ListNetworksAsync(ct)).FirstOrDefault(n => n.Id.StartsWith(request.Id, StringComparison.Ordinal));
            if (network is null) return DockerNetworkErrors.NotFound(request.Id, host.Name);
            if (DockerOwnership.IsProtectedNetwork(network.Name, network.Labels)) return DockerNetworkErrors.Protected(network.Name);
            if (network.Containers.Count > 0) return DockerNetworkErrors.InUse(network.Name, [.. network.Containers.Select(c => c.Container)]);
            switch (await api.RemoveNetworkAsync(network.Id, ct))
            {
                case NetworkRemoval.NotFound:
                    return DockerNetworkErrors.NotFound(network.Name, host.Name);
                case NetworkRemoval.InUse:
                    return DockerNetworkErrors.InUse(network.Name, []);
                case NetworkRemoval.Predefined:
                    return DockerNetworkErrors.Protected(network.Name);
            }
            await audit.RecordAsync(DockerAudit.NetworkDelete(workspaceId, dockerHostId, network.Name, network.Id, Project(network)), ct);
            return Result.Ok();
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result<DockerNetworkPruneResponse>> PruneAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        if (await apps.FindActiveRunOnHostAsync(workspaceId, dockerHostId, ct) is { } active)
            return DockerAppErrors.HostBusy(active.AppName, active.Mode.ToString().ToLowerInvariant());
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            // What is unused now, read on the server (not what the page showed); one that became used or vanished is skipped.
            var unused = (await api.ListNetworksAsync(ct))
                .Where(n => n.Containers.Count == 0 && !DockerOwnership.IsProtectedNetwork(n.Name, n.Labels))
                .ToList();
            var deleted = new List<string>();
            foreach (var network in unused)
            {
                if (await api.RemoveNetworkAsync(network.Id, ct) != NetworkRemoval.Removed) continue;
                deleted.Add(network.Name);
                await audit.RecordAsync(DockerAudit.NetworkDelete(workspaceId, dockerHostId, network.Name, network.Id, Project(network)), ct);
            }
            return new DockerNetworkPruneResponse(deleted);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    private static string? Project(HostNetwork network) => network.Labels.GetValueOrDefault(DockerLabels.ComposeProject);
}
