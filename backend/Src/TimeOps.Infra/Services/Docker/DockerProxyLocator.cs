using TimeOps.Application.Features.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DockerProxyStatus = TimeOps.Contracts.Docker.DockerProxyStatus;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// First implementation (spec "Proxy state"): the host's <c>role = proxy</c> application; not deployed = not installed;
/// otherwise its <c>traefik</c> container, from the stored containers or read now through <c>compose ps</c>.
/// </summary>
public sealed class DockerProxyLocator(IDockerAppRepository apps) : IDockerProxyLocator
{
    private const string Unhealthy = "unhealthy";

    public async Task<DockerProxyState> GetAsync(Guid workspaceId, Guid hostId, DockerClient? live, CancellationToken ct)
    {
        var proxy = await apps.FindProxyAsync(workspaceId, hostId, ct);
        if (proxy is null) return DockerProxyState.None;
        var version = DockerMappings.ReadMap(proxy.InputsJson).GetValueOrDefault(DockerProxy.VersionInput);
        if (!proxy.Deployed) return new DockerProxyState(DockerProxyStatus.NotInstalled, proxy.Id, proxy.Name, version, proxy.ContainersAt, null);

        IReadOnlyList<(string Service, string Name, string State, string Health)> containers;
        DateTime? checkedAt = proxy.ContainersAt;
        if (live is not null)
        {
            containers = (await live.PsAsync(new ComposeProject(proxy.ComposeProject), ct)).Select(c => (c.Service, c.Name, c.State, c.Health)).ToList();
            checkedAt = null;
        }
        else
        {
            containers = DockerMappings.ReadContainers(proxy.ContainersJson).Select(c => (c.Service, c.Name, c.State, c.Health)).ToList();
        }

        var container = containers.FirstOrDefault(c => c.Service == DockerProxy.Service);
        var status = container.Name is null || container.State != ContainerStates.Running
            ? DockerProxyStatus.Stopped
            : container.Health == Unhealthy ? DockerProxyStatus.Unhealthy : DockerProxyStatus.Running;
        return new DockerProxyState(status, proxy.Id, proxy.Name, version, checkedAt, container.Name);
    }
}
