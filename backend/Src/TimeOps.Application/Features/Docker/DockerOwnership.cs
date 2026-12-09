using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Who owns a container, image or volume of a Docker host: its compose project label against the workspace's
/// applications on that host (the one place). TimeOps itself (project <see cref="InstanceDomain.AppName"/>, a reserved
/// application name) and the proxy are recognised by their project even before they exist as applications.
/// </summary>
public static class DockerOwnership
{
    public static DockerManagedBy ManagedBy(string? project, IReadOnlyDictionary<string, DockerApp> appsByProject)
    {
        if (string.IsNullOrEmpty(project)) return new DockerManagedBy(DockerManagedKind.None, null, null, null);
        appsByProject.TryGetValue(project, out var app);
        if (project == InstanceDomain.AppName || app?.Role == DockerAppRole.Instance)
            return new DockerManagedBy(DockerManagedKind.Instance, app?.Id, app?.Name ?? project, project);
        if (project == DockerProxy.Project || app?.Role == DockerAppRole.Proxy)
            return new DockerManagedBy(DockerManagedKind.Proxy, app?.Id, app?.Name ?? project, project);
        return app is null
            ? new DockerManagedBy(DockerManagedKind.Project, null, null, project)
            : new DockerManagedBy(DockerManagedKind.App, app.Id, app.Name, project);
    }

    /// <summary>The applications of a host by compose project (<see cref="DockerApp.ComposeProject"/>), the input of <see cref="ManagedBy"/>.</summary>
    public static IReadOnlyDictionary<string, DockerApp> ByProject(IEnumerable<DockerApp> apps) =>
        apps.ToDictionary(a => a.ComposeProject, StringComparer.Ordinal);

    /// <summary>TimeOps' own container or volume: never stopped, restarted or deleted from TimeOps.</summary>
    public static bool IsProtected(DockerManagedBy owner) => owner.Kind == DockerManagedKind.Instance;
}
