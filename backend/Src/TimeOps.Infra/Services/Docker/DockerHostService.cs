using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerHostService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    IServerRepository servers,
    IWorkspaceRepository workspaces,
    DockerHostSessions sessions,
    IValidator<CreateDockerHostRequest> createValidator,
    TimeProvider time) : IDockerHostService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<DockerHostResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var list = await hosts.ListAsync(workspaceId, ct);
        var counts = await apps.CountByHostAsync(workspaceId, ct);
        var result = new List<DockerHostResponse>(list.Count);
        foreach (var host in list)
            result.Add(host.ToResponse(await servers.FindAsync(workspaceId, host.ServerId, ct), counts.GetValueOrDefault(host.Id)));
        return result;
    }

    public async Task<Result<DockerHostResponse>> GetAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        return await ResponseAsync(host, ct);
    }

    public async Task<Result<DockerHostResponse>> CreateAsync(Guid workspaceId, CreateDockerHostRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, request.ServerId, ct);
        if (server is null) return ServerErrors.NotFound(request.ServerId);
        if (await hosts.IsServerUsedAsync(workspaceId, server.Id, ct)) return DockerHostErrors.ServerTaken(server.Name);
        var name = string.IsNullOrWhiteSpace(request.Name) ? server.Name : request.Name.Trim();
        if (await hosts.NameExistsAsync(workspaceId, name, ct)) return DockerHostErrors.NameTaken(name);

        var host = new DockerHost(workspaceId, name, server.Id, actor, Now);
        // A first check right away; its failure is shown on the host (Docker not installed yet is a normal start).
        await CheckHostAsync(host, ct);
        await hosts.AddAsync(host, ct);
        await hosts.SaveChangesAsync(ct);
        return host.ToResponse(server, 0);
    }

    public async Task<Result<DockerHostResponse>> CheckAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        await CheckHostAsync(host, ct);
        await hosts.SaveChangesAsync(ct);
        return await ResponseAsync(host, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        if (await apps.HasAppsOnHostAsync(workspaceId, hostId, ct)) return DockerHostErrors.HasApplications(host.Name);
        hosts.Delete(host);
        await hosts.SaveChangesAsync(ct);
        return Result.Ok();
    }

    /// <summary>Records the versions, or why the check failed (SSH or docker); never throws for those.</summary>
    private async Task CheckHostAsync(DockerHost host, CancellationToken ct)
    {
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var versions = await session.Client.CheckAsync(ct);
            // A new host is ready at once for a compose declaring the shared network; an existing one is left as it is.
            await DockerSharedNetwork.EnsureAsync(session.Client, null, ct);
            host.RecordCheck(versions.DockerVersion, versions.ComposeVersion, versions.UsesSudo, Now);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            host.RecordCheckFailed(error.Message, Now);
        }
    }

    private async Task<DockerHostResponse> ResponseAsync(DockerHost host, CancellationToken ct)
    {
        var counts = await apps.CountByHostAsync(host.WorkspaceId, ct);
        return host.ToResponse(await servers.FindAsync(host.WorkspaceId, host.ServerId, ct), counts.GetValueOrDefault(host.Id));
    }
}
