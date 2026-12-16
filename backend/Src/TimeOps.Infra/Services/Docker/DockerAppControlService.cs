using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Start, stop and restart an application through the host-level <see cref="IDockerContainerService"/>: its containers in
/// dependency order (<see cref="ComposeOrder"/>: start dependencies first, stop them last), then read again with
/// <see cref="IDockerAppService.RefreshAsync"/> (containers and health recorded). System applications are refused.
/// </summary>
public sealed class DockerAppControlService(
    IDockerAppRepository apps,
    IDockerContainerService containers,
    IDockerAppService appService,
    ISecretProtector secrets,
    IWorkspaceAccessService access) : IDockerAppControlService
{
    public Task<Result<DockerAppResponse>> StartAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        RunAsync(workspaceId, appId, [DockerContainerAction.Start], ct);

    public Task<Result<DockerAppResponse>> StopAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        RunAsync(workspaceId, appId, [DockerContainerAction.Stop], ct);

    /// <summary>Stop all (dependents first), then start all (dependencies first): a dependency never restarts under a running app.</summary>
    public Task<Result<DockerAppResponse>> RestartAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        RunAsync(workspaceId, appId, [DockerContainerAction.Stop, DockerContainerAction.Start], ct);

    private async Task<Result<DockerAppResponse>> RunAsync(Guid workspaceId, Guid appId, IReadOnlyList<DockerContainerAction> steps, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role != DockerAppRole.App) return DockerAppErrors.System(app.Name);
        if (await access.RequireEnvironmentAsync(workspaceId, app.EnvironmentId, ct) is { IsFailed: true } denied) return denied;
        if (await apps.HasActiveRunAsync(workspaceId, appId, ct)) return DockerAppErrors.RunActive(app.Name);

        var listed = await containers.ListAsync(workspaceId, app.DockerHostId, ct);
        if (listed.IsFailed) return listed.ToResult();
        var rank = ComposeOrder.StartOrder(secrets.RevealCompose(workspaceId, app.ComposeCiphertext))
            .Select((service, index) => (service, index)).ToDictionary(p => p.service, p => p.index, StringComparer.Ordinal);
        int Rank(string? service) => service is not null && rank.TryGetValue(service, out var index) ? index : int.MaxValue;
        var startOrder = listed.Value.Items.Where(c => c.Project == app.ComposeProject)
            .OrderBy(c => Rank(c.Service)).ThenBy(c => c.Name, StringComparer.Ordinal).Select(c => c.Name).ToList();
        if (startOrder.Count == 0) return DockerAppErrors.NoContainers(app.Name);

        foreach (var step in steps)
        {
            var names = step == DockerContainerAction.Stop ? [.. Enumerable.Reverse(startOrder)] : startOrder;
            var done = await containers.ActAsync(workspaceId, app.DockerHostId, new DockerContainerActionRequest(step, names), ct);
            if (done.IsFailed) return done;
        }
        return await appService.RefreshAsync(workspaceId, appId, ct);
    }
}
