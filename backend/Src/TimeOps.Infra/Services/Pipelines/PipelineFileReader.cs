using FluentResults;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Pipelines;

/// <summary>What the names in a pipeline file mean in a workspace.</summary>
/// <param name="Repositories">By source name; empty when only the deploy steps run.</param>
/// <param name="Apps">The applications of every deploy step.</param>
public sealed record PipelineTargets(DockerHost Host, IReadOnlyDictionary<string, SourceRepository> Repositories, IReadOnlyList<DockerApp> Apps);

/// <summary>Where a deploy step works. <paramref name="Group"/>: null without a variable.</summary>
public sealed record PipelineDeployTargets(IReadOnlyList<DockerApp> Apps, VariableGroup? Group);

/// <summary>Parses a pipeline file and looks its names up: on save, when a run starts and before a deploy step (things change).</summary>
public sealed class PipelineFileReader(
    IDockerHostRepository hosts,
    ISourceRepositoryRepository repositories,
    IDockerAppRepository apps,
    IVariableGroupRepository groups,
    IWorkspaceVariableRepository variables)
{
    /// <param name="deployOnly">Nothing is built: the sources may be gone.</param>
    public async Task<Result<(PipelineDefinition Definition, PipelineTargets Targets)>> ReadAsync(string yaml, Guid workspaceId, bool deployOnly,
        CancellationToken ct)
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
        var found = new Dictionary<string, SourceRepository>(StringComparer.Ordinal);
        if (!deployOnly)
        {
            var known = await repositories.ListAsync(workspaceId, ct);
            foreach (var source in definition.Sources)
            {
                if (known.FirstOrDefault(r => r.Name == source.Repository) is not { } repository)
                    return PipelineErrors.RepositoryMissing(source.Name, source.Repository);
                found[source.Name] = repository;
            }
        }
        var deployed = new List<DockerApp>();
        foreach (var step in definition.Steps.OfType<PipelineDeployStep>())
        {
            var targets = await FindDeployAsync(workspaceId, host.Id, host.Name, step, ct);
            if (targets.IsFailed) return targets.ToResult();
            deployed.AddRange(targets.Value.Apps);
        }
        return (definition, new PipelineTargets(host, found, deployed));
    }

    /// <summary>
    /// The applications and the group of a step. With a variable, every application must get it from that group: setting it
    /// anywhere else would change nothing, and the step would still look successful.
    /// </summary>
    public async Task<Result<PipelineDeployTargets>> FindDeployAsync(Guid workspaceId, Guid hostId, string hostName, PipelineDeployStep step,
        CancellationToken ct)
    {
        // System applications (the proxy, TimeOps itself) have their own pages and are never deployed from here.
        var onHost = (await apps.ListOnHostAsync(workspaceId, hostId, ct)).Where(a => a.Role == DockerAppRole.App).ToDictionary(a => a.Name);
        var found = new List<DockerApp>();
        foreach (var name in step.Apps)
        {
            if (!onHost.TryGetValue(name, out var app)) return PipelineErrors.AppMissing(step.Name, name, hostName);
            found.Add(app);
        }
        if (step.Variable is not { } variable) return new PipelineDeployTargets(found, null);

        var all = await groups.ListAsync(workspaceId, ct);
        if (all.FirstOrDefault(g => g.Name == variable.Group) is not { } group) return PipelineErrors.GroupMissing(step.Name, variable.Group);
        if (group.Scopes.Count > 0) return PipelineErrors.GroupScoped(step.Name, group.Name);
        foreach (var app in found)
        {
            if (!app.VariableRefs().Contains(variable.Name, StringComparer.Ordinal)) return PipelineErrors.VariableNotUsed(step.Name, app.Name, variable.Name);
            var attached = app.VariableGroupIds();
            var position = attached.ToList().IndexOf(group.Id);
            if (position < 0) return PipelineErrors.GroupNotAttached(step.Name, app.Name, group.Name);
            // The last attached group holding the name wins (GroupResolution): a later one would hide this value.
            var later = attached.Skip(position + 1).ToList();
            if ((await variables.ListInGroupsAsync(workspaceId, later, [variable.Name], ct)).FirstOrDefault() is { } hiding)
                return PipelineErrors.VariableFromOtherGroup(step.Name, app.Name, variable.Name, group.Name,
                    all.FirstOrDefault(g => g.Id == hiding.GroupId)?.Name ?? string.Empty);
        }
        return new PipelineDeployTargets(found, group);
    }
}
