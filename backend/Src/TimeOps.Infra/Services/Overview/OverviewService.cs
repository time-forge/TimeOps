using FluentResults;
using TimeOps.Application.Features.Audit;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Overview;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Overview;
using TimeOps.Contracts.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DomainRunStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Overview;

/// <summary>
/// The Overview page (spec 2026-12-08-overview-by-runtime-design): counts and short lists through the existing named
/// queries (a list with <c>take: 0</c> answers a count). A runtime the mode hides is not read at all.
/// </summary>
public sealed class OverviewService(
    IWorkspaceRepository workspaces,
    ISettingValueService settings,
    IServerRepository servers,
    IRunRepository runs,
    IDockerHostRepository dockerHosts,
    IDockerAppRepository dockerApps,
    IClusterRepository clusters,
    IAppRepository apps) : IOverviewService
{
    public async Task<Result<OverviewResponse>> GetAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var mode = (await settings.GetAsync(SettingSections.Navigation, workspaceId, ct)).Value.RuntimeMode;
        var showDocker = mode != RuntimeMode.Kubernetes;
        var showKubernetes = mode != RuntimeMode.Docker;

        var (_, serverTotal) = await servers.ListAsync(workspaceId, new ServerFilter(null, null), 0, 0, ct);
        var (_, serverReady) = await servers.ListAsync(workspaceId, new ServerFilter(ServerStatus.Ready, null), 0, 0, ct);

        // Runs: provisioning always, then the runtimes shown; newest of each source, merged.
        var recent = new List<OverviewRunResponse>();
        var (provisionRuns, runTotal) = await runs.ListAsync(workspaceId, new RunFilter(null, null, null), 0, OverviewLimits.RecentRuns, ct);
        var (_, running) = await runs.ListAsync(workspaceId, new RunFilter(DomainRunStatus.Running, null, null), 0, 0, ct);
        recent.AddRange(provisionRuns.Select(r =>
            new OverviewRunResponse(OverviewRunKind.Provision, r.Id, r.Profile, r.ServerName, r.Status.ToContract(), r.QueuedAt)));

        OverviewDockerResponse? docker = null;
        if (showDocker)
        {
            var (dockerRuns, dockerRunTotal) = await dockerApps.ListRunsAsync(workspaceId, new DockerAppRunFilter(null, null, null), 0,
                OverviewLimits.RecentRuns, ct);
            var (_, dockerRunning) = await dockerApps.ListRunsAsync(workspaceId, new DockerAppRunFilter(null, DomainRunStatus.Running, null), 0, 0, ct);
            runTotal += dockerRunTotal;
            running += dockerRunning;
            recent.AddRange(dockerRuns.Select(r =>
                new OverviewRunResponse(OverviewRunKind.DockerApp, r.Id, r.Mode.Label(), r.AppName, r.Status.ToContract(), r.QueuedAt)));

            var hosts = await dockerHosts.ListAsync(workspaceId, ct);
            var appsByHost = await dockerApps.CountByHostAsync(workspaceId, ct);
            var (_, appCount) = await dockerApps.ListAsync(workspaceId, new DockerAppFilter(null, null), 0, 0, ct);
            docker = new OverviewDockerResponse(hosts.Count, appCount, await dockerApps.CountDeployedAsync(workspaceId, ct),
                hosts.Take(OverviewLimits.Items)
                    .Select(h => new OverviewDockerHostResponse(h.Id, h.Name, h.DockerVersion, appsByHost.GetValueOrDefault(h.Id), h.CheckError,
                        h.CheckedAt))
                    .ToList());
        }

        OverviewKubernetesResponse? kubernetes = null;
        if (showKubernetes)
        {
            var (appRuns, appRunTotal) = await apps.ListRunsAsync(workspaceId, new AppRunFilter(null, null, null, null), 0, OverviewLimits.RecentRuns, ct);
            var (_, appRunning) = await apps.ListRunsAsync(workspaceId, new AppRunFilter(null, DomainRunStatus.Running, null, null), 0, 0, ct);
            runTotal += appRunTotal;
            running += appRunning;
            recent.AddRange(appRuns.Select(r =>
                new OverviewRunResponse(OverviewRunKind.Application, r.Id, r.Mode.Label(), r.AppName, r.Status.ToContract(), r.QueuedAt)));

            var list = await clusters.ListAsync(workspaceId, ct);
            kubernetes = new OverviewKubernetesResponse(list.Count, list.Count(c => c.Status == ClusterStatus.Ready), list.Sum(c => c.NodeCount),
                list.Take(OverviewLimits.Items)
                    .Select(c => new OverviewClusterResponse(c.Id, c.Name, c.Status.ToContract(), c.KubeVersion, c.NodeCount))
                    .ToList());
        }

        var newest = recent.OrderByDescending(r => r.QueuedAt).ThenByDescending(r => r.Id).Take(OverviewLimits.RecentRuns).ToList();
        return new OverviewResponse(mode, new OverviewServersResponse(serverTotal, serverReady), new OverviewRunsResponse(running, runTotal, newest),
            docker, kubernetes);
    }
}
