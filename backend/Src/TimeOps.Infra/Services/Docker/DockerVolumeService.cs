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
/// Volumes of a Docker host through the Docker API over its SSH session (<see cref="DockerHostSessions"/>): read on demand,
/// nothing stored; a compose project's or every volume of the host. Any volume no container uses may be removed (the
/// person is responsible), except TimeOps' own (its database).
/// </summary>
public sealed class DockerVolumeService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    DockerHostSessions sessions,
    IValidator<DockerVolumeListRequest> listValidator,
    IValidator<DeleteDockerVolumeRequest> deleteValidator,
    IAuditService audit) : IDockerVolumeService
{
    public async Task<Result<DockerVolumeListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, DockerVolumeListRequest request,
        CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var appsByProject = DockerOwnership.ByProject(await apps.ListOnHostAsync(workspaceId, dockerHostId, ct));
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var volumes = await api.ListVolumesAsync(request.Project, ct);
            // Every container of the host for a host-wide list: a volume may be mounted by another project's container.
            var containers = request.Project is { } project ? await api.ListProjectMountsAsync(project, ct) : await api.ListAllMountsAsync(ct);
            var sizes = request.Sizes == true ? await api.VolumeSizesAsync(ct) : null;

            var items = volumes.Select(v =>
            {
                var mounts = containers
                    .SelectMany(c => c.Mounts.Where(m => m.Type == ContainerMount.VolumeType && m.Name == v.Name)
                        .Select(m => new DockerVolumeMountResponse(c.Service, c.Container, m.Destination, m.ReadOnly)))
                    .ToList();
                var owner = DockerOwnership.ManagedBy(v.Project, appsByProject);
                return new DockerVolumeResponse(v.Name, v.ComposeVolume, v.Driver, v.CreatedAt, v.Mountpoint,
                    sizes?.GetValueOrDefault(v.Name), mounts, mounts.Count == 0 && !DockerOwnership.IsProtected(owner), owner);
            }).ToList();
            var binds = containers
                .SelectMany(c => c.Mounts.Where(m => m.Type == ContainerMount.BindType && m.Source is { Length: > 0 })
                    .Select(m => new DockerBindMountResponse(c.Service, c.Container, m.Source!, m.Destination, m.ReadOnly)))
                .ToList();
            return new DockerVolumeListResponse(request.Project, items, binds);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerVolumeRequest request, CancellationToken ct)
    {
        var validation = await deleteValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        string? project;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var volume = await api.InspectVolumeAsync(request.Name, ct);
            if (volume is null) return DockerVolumeErrors.NotFound(request.Name, host.Name);
            // Never TimeOps' own volume (its database); anything else is the person's call (Docker refuses one in use).
            var owner = DockerOwnership.ManagedBy(volume.Project, DockerOwnership.ByProject(await apps.ListOnHostAsync(workspaceId, dockerHostId, ct)));
            if (DockerOwnership.IsProtected(owner)) return DockerVolumeErrors.NotDeletable(request.Name);
            project = volume.Project;
            switch (await api.RemoveVolumeAsync(request.Name, ct))
            {
                case VolumeRemoval.NotFound:
                    return DockerVolumeErrors.NotFound(request.Name, host.Name);
                case VolumeRemoval.InUse:
                    return DockerVolumeErrors.InUse(request.Name, await api.ListVolumeUsersAsync(request.Name, ct));
            }
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await audit.RecordAsync(DockerAudit.VolumeDelete(workspaceId, dockerHostId, request.Name, project), ct);
        return Result.Ok();
    }
}
