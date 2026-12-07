using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;
using DockerProxyStatus = TimeOps.Contracts.Docker.DockerProxyStatus;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Settings → Instance domain (spec 2026-12-07-instance-domain-design). TimeOps is the system application <c>timeops</c>
/// (<see cref="DockerAppRole.Instance"/>, never run) of the host it runs on; its one domain goes through
/// <see cref="IDockerAppDomainService"/> like any other (DNS check, route sync, certificate, audit).
/// </summary>
public sealed class InstanceDomainService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IDockerProxyLocator locator,
    IDockerAppDomainService domains,
    DockerHostSessions sessions,
    ISecretProtector secrets,
    IValidator<SetInstanceDomainRequest> validator,
    TimeProvider time) : IInstanceDomainService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<InstanceDomainResponse>> GetAsync(Guid workspaceId, CancellationToken ct)
    {
        var targets = new List<InstanceDomainTargetResponse>();
        foreach (var host in await hosts.ListAsync(workspaceId, ct))
        {
            var proxy = await locator.GetAsync(workspaceId, host.Id, null, ct);
            if (proxy.Status != DockerProxyStatus.NotInstalled) targets.Add(Target(host));
        }

        var app = await apps.FindInstanceAsync(workspaceId, ct);
        if (app is null) return new InstanceDomainResponse(targets, null, null, null);
        var appHost = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
        var list = await domains.ListAsync(workspaceId, app.Id, ct);
        if (list.IsFailed) return list.ToResult<InstanceDomainResponse>();
        return new InstanceDomainResponse(targets, appHost is null ? null : Target(appHost), app.Id, list.Value.Domains.FirstOrDefault());
    }

    public async Task<Result<InstanceDomainResponse>> SetAsync(Guid workspaceId, SetInstanceDomainRequest request, string actor, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        // TODO: cluster domains (ingress on the cluster TimeOps runs in) once clusters have domains.
        if (request.TargetKind == InstanceDomainTargetKind.Cluster) return InstanceDomainErrors.ClusterUnsupported;

        var host = await hosts.FindAsync(workspaceId, request.TargetId, ct);
        if (host is null) return DockerHostErrors.NotFound(request.TargetId);
        var proxy = await locator.GetAsync(workspaceId, host.Id, null, ct);
        if (proxy.Status == DockerProxyStatus.NotInstalled) return InstanceDomainErrors.NoProxy(host.Name);
        var running = await RunsHereAsync(host, ct);
        if (running.IsFailed) return running.ToResult<InstanceDomainResponse>();
        if (!running.Value) return InstanceDomainErrors.NotHere(host.Name);

        var existing = await apps.FindInstanceAsync(workspaceId, ct);
        var save = new SaveDockerDomainRequest(request.Hostname, null, false, InstanceDomain.Service, InstanceDomain.Port, request.Https ?? true, null,
            request.Hsts ?? false);
        if (existing is not null && existing.DockerHostId == host.Id)
        {
            var current = existing.Domains.FirstOrDefault();
            var updated = current is null
                ? await domains.CreateAsync(workspaceId, existing.Id, save, actor, ct)
                : await domains.UpdateAsync(workspaceId, existing.Id, current.Id, save, actor, ct);
            return updated.IsFailed ? updated.ToResult<InstanceDomainResponse>() : await GetAsync(workspaceId, ct);
        }

        // New, or moved to another host: the new application and its domain first, so a refused domain leaves the old
        // one working; the old host's route goes once the new one is saved (its route sync removes the file there).
        // A user application of that name from before the name was reserved would be taken over.
        if (await apps.NameExistsAsync(workspaceId, host.Id, InstanceDomain.AppName, ct))
            return DockerAppErrors.NameTaken(InstanceDomain.AppName, host.Name);
        var app = new DockerApp(workspaceId, host.Id, InstanceDomain.AppName, secrets.ProtectCompose(workspaceId, InstanceDomain.Compose),
            DockerApp.DefaultTimeoutSeconds, actor, Now, DockerAppRole.Instance);
        app.RecordExternal();
        await apps.AddAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        var created = await domains.CreateAsync(workspaceId, app.Id, save, actor, ct);
        if (created.IsFailed)
        {
            // Nothing half-made: the application created for this domain goes with it.
            apps.Delete(app);
            await apps.SaveChangesAsync(ct);
            return created.ToResult<InstanceDomainResponse>();
        }
        if (existing is not null)
        {
            var removed = await RemoveAsync(workspaceId, existing, ct);
            if (removed.IsFailed) return removed.ToResult<InstanceDomainResponse>();
        }
        return await GetAsync(workspaceId, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, CancellationToken ct)
    {
        var app = await apps.FindInstanceAsync(workspaceId, ct);
        if (app is null) return InstanceDomainErrors.NotFound;
        return await RemoveAsync(workspaceId, app, ct);
    }

    /// <summary>Its domains through the domain service (audit, route sync of the host), then the application.</summary>
    private async Task<Result> RemoveAsync(Guid workspaceId, DockerApp app, CancellationToken ct)
    {
        foreach (var id in app.Domains.Select(d => d.Id).ToList())
        {
            var deleted = await domains.DeleteAsync(workspaceId, app.Id, id, ct);
            if (deleted.IsFailed) return deleted;
        }
        apps.Delete(app);
        await apps.SaveChangesAsync(ct);
        return Result.Ok();
    }

    /// <summary>Whether the compose project install.sh starts has a running <c>timeops</c> container on the host.</summary>
    private async Task<Result<bool>> RunsHereAsync(DockerHost host, CancellationToken ct)
    {
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var containers = await session.Client.PsAsync(new ComposeProject(InstanceDomain.AppName), ct);
            return containers.Any(c => c.Service == InstanceDomain.Service && c.State == ContainerStates.Running);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    private static InstanceDomainTargetResponse Target(DockerHost host) =>
        new(InstanceDomainTargetKind.DockerHost, host.Id, host.Name, host.PublicIpv4, host.PublicIpv6);
}
