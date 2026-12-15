using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceAccessService(
    ICurrentActor actor,
    IUserRepository users,
    IWorkspaceMemberRepository members,
    IRolePermissionRepository permissions) : IWorkspaceAccessService
{
    public async Task<bool> IsSystemAdminAsync(CancellationToken ct) =>
        actor.UserId is { } userId && await users.HasRoleAsync(userId, Roles.SystemAdmin, ct);

    public async Task<string?> GetRoleAsync(Guid workspaceId, CancellationToken ct) =>
        (await ListRolesAsync([workspaceId], ct)).GetValueOrDefault(workspaceId);

    public async Task<IReadOnlySet<string>> ListPermissionsAsync(Guid workspaceId, CancellationToken ct) =>
        await GetRoleAsync(workspaceId, ct) switch
        {
            null => new HashSet<string>(),
            WorkspaceRoles.Admin => Permissions.All.ToHashSet(),
            // A grant of a permission that no longer exists means nothing.
            var role => (await permissions.ListAsync(WorkspaceRoles.IdOf(role), ct)).Where(Permissions.IsKnown).ToHashSet(),
        };

    public async Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct)
    {
        if (actor.UserId is not { } userId) return new Dictionary<Guid, string>();
        if (await IsSystemAdminAsync(ct)) return workspaceIds.ToDictionary(id => id, _ => WorkspaceRoles.Admin);
        return await members.ListRolesAsync(userId, workspaceIds, ct);
    }
}
