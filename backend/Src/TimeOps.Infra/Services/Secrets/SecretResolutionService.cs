using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Secrets;

public sealed class SecretResolutionService(IWorkspaceSecretRepository secrets) : ISecretResolutionService
{
    public async Task<ResolvedSecrets> ResolveAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, IReadOnlyCollection<string> names,
        CancellationToken ct) =>
        SecretResolution.Resolve(groupIds, names, await secrets.ListInGroupsAsync(workspaceId, groupIds, names, ct));

    public async Task<bool> ResolvesFromAsync(App app, IReadOnlyList<Guid> groupIds, string name, Guid groupId, CancellationToken ct)
    {
        if (!app.SecretRefs().Contains(name, StringComparer.Ordinal)) return false;
        var resolved = await ResolveAsync(app.WorkspaceId, groupIds, [name], ct);
        return resolved.Found.TryGetValue(name, out var secret) && secret.GroupId == groupId;
    }
}
