using TimeOps.Application.Features.Variables;
using TimeOps.Application.Services;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Variables;

public sealed class VariableResolutionService(IWorkspaceVariableRepository variables) : IVariableResolutionService
{
    public async Task<ResolvedVariables> ResolveAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, IReadOnlyCollection<string> names,
        CancellationToken ct) =>
        VariableResolution.Resolve(groupIds, names, await variables.ListInGroupsAsync(workspaceId, groupIds, names, ct));
}
