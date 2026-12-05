using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Contracts.Docker;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerTemplateService(DockerTemplateCatalog catalog) : IDockerTemplateService
{
    public IReadOnlyList<DockerTemplateResponse> List() => [.. catalog.All.Select(t => t.ToResponse())];
}
