using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceAccessService(
    ICurrentActor actor,
    IUserRepository users,
    IWorkspaceMemberRepository members,
    IRolePermissionRepository permissions,
    IEnvironmentRepository environments) : IWorkspaceAccessService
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

    public async Task<Result> RequireAsync(Guid workspaceId, string permission, CancellationToken ct) =>
        (await ListPermissionsAsync(workspaceId, ct)).Contains(permission) ? Result.Ok() : WorkspaceErrors.PermissionRequired(permission);

    public async Task<Result> RequireEnvironmentAsync(Guid workspaceId, Guid? environmentId, CancellationToken ct) =>
        environmentId is { } id && await environments.FindAsync(workspaceId, id, ct) is { Protected: true }
            ? await RequireAsync(workspaceId, Permissions.Apps.DeployProtected, ct)
            : Result.Ok();

    public async Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct)
    {
        if (actor.UserId is not { } userId) return new Dictionary<Guid, string>();
        if (await IsSystemAdminAsync(ct)) return workspaceIds.ToDictionary(id => id, _ => WorkspaceRoles.Admin);
        return await members.ListRolesAsync(userId, workspaceIds, ct);
    }
}
