using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Contracts.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>System templates (the proxy) are created by TimeOps only: listed only when asked (an existing application's page).</summary>
public sealed class DockerTemplateService(DockerTemplateCatalog catalog) : IDockerTemplateService
{
    public IReadOnlyList<DockerTemplateResponse> List(bool includeSystem) =>
        [.. catalog.All.Where(t => includeSystem || t.Category != DockerProxy.SystemCategory).Select(t => t.ToResponse())];
}
