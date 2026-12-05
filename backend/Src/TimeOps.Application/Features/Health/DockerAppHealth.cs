using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Health;

/// <summary>
/// Classifies a Docker application's containers (<c>compose ps</c>, read by Refresh or at the end of a run) into a health
/// report (spec 2026-12-05-app-health-monitoring-design, phase 2). Pure.
/// </summary>
public static class DockerAppHealth
{
    private const string Running = "running";
    private const string Restarting = "restarting";
    private const string Created = "created";
    private const string Unhealthy = "unhealthy";
    private const string Starting = "starting";
    private const string NotDeployedMessage = "Nothing deployed yet.";
    private const string NoContainersMessage = "No container of the application runs on the host.";
    private const string StoppedMessage = "No container runs.";
    private const string HealthSeparator = " · ";
    private const string StatusSeparator = ", ";

    /// <param name="deployed">The application's last successful run was an apply (not uninstalled).</param>
    public static AppHealthReport FromContainers(Guid workspaceId, Guid appId, Guid dockerHostId, bool deployed, IReadOnlyList<ContainerInfo> containers)
    {
        if (!deployed) return Report(workspaceId, appId, dockerHostId, AppHealthState.NotDeployed, AppHealthReason.NotDeployed, NotDeployedMessage, []);
        if (containers.Count == 0)
            return Report(workspaceId, appId, dockerHostId, AppHealthState.Stopped, AppHealthReason.ContainersStopped, NoContainersMessage, []);

        var running = containers.Where(c => c.State == Running).ToList();
        // A container that exited or died next to running ones, one restarting, or a failing health check.
        var failing = containers.Where(c => (c.State != Running && running.Count > 0 && c.State != Created) || c.State == Restarting
                                            || (c.State == Running && c.Health == Unhealthy)).ToList();
        if (failing.Count > 0)
            return Report(workspaceId, appId, dockerHostId, AppHealthState.Degraded, AppHealthReason.ContainerFailing, Describe(failing[0]), failing);
        if (running.Count == 0)
            return Report(workspaceId, appId, dockerHostId, AppHealthState.Stopped, AppHealthReason.ContainersStopped, StoppedMessage, containers);

        var starting = containers.Where(c => c.State == Created || c.Health == Starting).ToList();
        return starting.Count > 0
            ? Report(workspaceId, appId, dockerHostId, AppHealthState.Progressing, AppHealthReason.Progressing, Describe(starting[0]), [])
            : Report(workspaceId, appId, dockerHostId, AppHealthState.Healthy, AppHealthReason.Ok, null, []);
    }

    /// <summary>A failed Refresh: an unreachable host by error code, anything else <c>check_failed</c>; null when the application is gone.</summary>
    public static AppHealthReport? FromError(Guid workspaceId, Guid appId, Guid? dockerHostId, AppError error) =>
        error.Code switch
        {
            DockerAppErrors.Codes.NotFound => null,
            DockerHostErrors.Codes.Unreachable =>
                Report(workspaceId, appId, dockerHostId, AppHealthState.Unknown, AppHealthReason.HostUnreachable, error.Message, []),
            _ => Report(workspaceId, appId, dockerHostId, AppHealthState.Unknown, AppHealthReason.CheckFailed, error.Message, []),
        };

    private static AppHealthReport Report(Guid workspaceId, Guid appId, Guid? dockerHostId, AppHealthState state, AppHealthReason reason,
        string? message, IReadOnlyList<ContainerInfo> objects) =>
        AppHealthReport.Create(AppHealthKind.DockerApplication, workspaceId, appId, state, reason, message, objects: objects.Select(Describe),
            dockerHostId: dockerHostId);

    /// <summary>"db (shop-db-1): exited, Exited (1) 2 minutes ago".</summary>
    private static string Describe(ContainerInfo c) =>
        $"{c.Service} ({c.Name}): {c.State}{(c.Health.Length > 0 ? HealthSeparator + c.Health : "")}{(c.Status.Length > 0 ? StatusSeparator + c.Status : "")}";
}
