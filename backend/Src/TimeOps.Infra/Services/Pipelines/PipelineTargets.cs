using FluentResults;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Pipelines;

/// <summary>What the names in a pipeline file mean in a workspace.</summary>
/// <param name="Repositories">By source name.</param>
internal sealed record PipelineTargets(DockerHost Host, IReadOnlyDictionary<string, SourceRepository> Repositories)
{
    /// <summary>Parses the file and looks its names up: the checks of a save, repeated when a run starts (things get renamed).</summary>
    public static async Task<Result<(PipelineDefinition Definition, PipelineTargets Targets)>> ReadAsync(string yaml, Guid workspaceId,
        IDockerHostRepository hosts, ISourceRepositoryRepository repositories, CancellationToken ct)
    {
        PipelineDefinition definition;
        try
        {
            definition = PipelineParser.Parse(yaml);
        }
        catch (PipelineFormatException error)
        {
            return PipelineErrors.Invalid(error.Message).CausedBy(error);
        }

        if ((await hosts.ListAsync(workspaceId, ct)).FirstOrDefault(h => h.Name == definition.DockerHost) is not { } host)
            return PipelineErrors.HostMissing(definition.DockerHost);
        var known = await repositories.ListAsync(workspaceId, ct);
        var found = new Dictionary<string, SourceRepository>(StringComparer.Ordinal);
        foreach (var source in definition.Sources)
        {
            if (known.FirstOrDefault(r => r.Name == source.Repository) is not { } repository)
                return PipelineErrors.RepositoryMissing(source.Name, source.Repository);
            found[source.Name] = repository;
        }
        return (definition, new PipelineTargets(host, found));
    }
}
