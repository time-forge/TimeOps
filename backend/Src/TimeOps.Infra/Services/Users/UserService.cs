using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Application.Features.Users;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Domains.Share;

namespace TimeOps.Infra.Services.Users;

public sealed class UserService(
    UserManager<User> users,
    IUserRepository userRepository,
    IWorkspaceRepository workspaces,
    IWorkspaceMemberRepository members,
    IRoleRepository roleRepository,
    ICurrentActor actor,
    IAuditService audit,
    IValidator<CreateUserRequest> createValidator,
    IValidator<UpdateUserRolesRequest> rolesValidator,
    TimeProvider time) : IUserService
{
    public async Task<Result<IReadOnlyList<UserResponse>>> ListAsync(CancellationToken ct)
    {
        var all = await userRepository.ListAsync(ct);
        var systemAdmins = await userRepository.ListIdsWithRoleAsync(Roles.SystemAdmin, ct);
        var roles = (await members.ListAllAsync(ct)).ToLookup(m => m.UserId);
        var names = await WorkspaceNamesAsync(ct);
        var roleNames = (await roleRepository.ListAsync(ct)).ToDictionary(r => r.Id, r => r.Name!);
        return Result.Ok<IReadOnlyList<UserResponse>>(
            all.Select(u => ToResponse(u, systemAdmins.Contains(u.Id), roles[u.Id], names, roleNames)).ToList());
    }

    public async Task<Result<UserResponse>> CreateAsync(CreateUserRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var names = await WorkspaceNamesAsync(ct);
        if (UnknownWorkspace(request, names) is { } unknown) return unknown;
        var roleIds = await WorkspaceRoleIdsAsync(ct);
        if (UnknownRole(request, roleIds) is { } unknownRole) return unknownRole;

        var now = time.GetUtcNow().UtcDateTime;
        var user = new User(request.Email, now);
        var roles = request.Workspaces
            .Select(w => new WorkspaceMember(w.WorkspaceId, user.Id, roleIds[w.Role], ActorName, now)).ToList();

        // Tracked first: UserManager.CreateAsync saves once, so the user never exists without its roles.
        foreach (var role in roles) await members.AddAsync(role, ct);
        if (request.IsSystemAdmin) await userRepository.AddToRoleAsync(user.Id, Roles.SystemAdmin, ct);
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded) return AuthErrors.Rejected(created.Errors);

        var response = ToResponse(user, request.IsSystemAdmin, roles, names, NamesOf(roleIds));
        await audit.RecordAsync(AuthAudit.UserCreated(user, request.IsSystemAdmin, response.Workspaces), CancellationToken.None);
        return response;
    }

    public async Task<Result<UserResponse>> UpdateRolesAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken ct)
    {
        var validation = await rolesValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (userId == actor.UserId) return UserErrors.OwnRoles;

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return UserErrors.NotFound(userId);
        var names = await WorkspaceNamesAsync(ct);
        if (UnknownWorkspace(request, names) is { } unknown) return unknown;
        var roleIds = await WorkspaceRoleIdsAsync(ct);
        if (UnknownRole(request, roleIds) is { } unknownRole) return unknownRole;

        var now = time.GetUtcNow().UtcDateTime;
        var current = (await members.ListForUserAsync(userId, ct)).ToDictionary(m => m.WorkspaceId);
        var roles = new List<WorkspaceMember>();
        foreach (var wanted in request.Workspaces)
        {
            var roleId = roleIds[wanted.Role];
            if (current.Remove(wanted.WorkspaceId, out var member))
            {
                if (member.RoleId != roleId) member.ChangeRole(roleId, ActorName, now);
            }
            else
            {
                member = new WorkspaceMember(wanted.WorkspaceId, userId, roleId, ActorName, now);
                await members.AddAsync(member, ct);
            }
            roles.Add(member);
        }
        foreach (var removed in current.Values) members.Delete(removed);

        var wasSystemAdmin = await userRepository.HasRoleAsync(userId, Roles.SystemAdmin, ct);
        if (request.IsSystemAdmin && !wasSystemAdmin) await userRepository.AddToRoleAsync(userId, Roles.SystemAdmin, ct);
        if (!request.IsSystemAdmin && wasSystemAdmin) await userRepository.RemoveFromRoleAsync(userId, Roles.SystemAdmin, ct);
        await members.SaveChangesAsync(ct);

        var response = ToResponse(user, request.IsSystemAdmin, roles, names, NamesOf(roleIds));
        await audit.RecordAsync(AuthAudit.UserRolesUpdated(user, request.IsSystemAdmin, response.Workspaces), CancellationToken.None);
        return response;
    }

    public async Task<Result> LockAsync(Guid userId, CancellationToken ct)
    {
        if (userId == actor.UserId) return UserErrors.OwnAccount;
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return UserErrors.NotFound(userId);
        if (await userRepository.TryLockAsync(userId, time.GetUtcNow().UtcDateTime, ct))
            await audit.RecordAsync(AuthAudit.UserLocked(user), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<Result> UnlockAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return UserErrors.NotFound(userId);
        if (await userRepository.TryUnlockAsync(userId, ct))
            await audit.RecordAsync(AuthAudit.UserUnlocked(user), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<Result> DeleteAsync(Guid userId, CancellationToken ct)
    {
        if (userId == actor.UserId) return UserErrors.OwnAccount;
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await userRepository.TryDeleteAsync(userId, ct)) return UserErrors.NotFound(userId);
        await audit.RecordAsync(AuthAudit.UserDeleted(user), CancellationToken.None);
        return Result.Ok();
    }

    private string ActorName => actor.Name ?? AggregateRoot.SystemActor;

    private static AppError? UnknownWorkspace(IUserRolesRequest request, Dictionary<Guid, string> names) =>
        request.Workspaces.FirstOrDefault(w => !names.ContainsKey(w.WorkspaceId)) is { } unknown
            ? WorkspaceErrors.NotFound(unknown.WorkspaceId)
            : null;

    private static AppError? UnknownRole(IUserRolesRequest request, Dictionary<string, Guid> roleIds) =>
        request.Workspaces.FirstOrDefault(w => !roleIds.ContainsKey(w.Role)) is { } unknown ? RoleErrors.NotFound(unknown.Role) : null;

    /// <summary>The roles a member can have, by name; never an installation-wide one.</summary>
    private async Task<Dictionary<string, Guid>> WorkspaceRoleIdsAsync(CancellationToken ct) =>
        (await roleRepository.ListAsync(ct)).Where(r => r.IsWorkspaceRole).ToDictionary(r => r.Name!, r => r.Id, StringComparer.Ordinal);

    private static Dictionary<Guid, string> NamesOf(Dictionary<string, Guid> roleIds) => roleIds.ToDictionary(r => r.Value, r => r.Key);

    private async Task<Dictionary<Guid, string>> WorkspaceNamesAsync(CancellationToken ct) =>
        (await workspaces.ListAsync(ct)).ToDictionary(w => w.Id, w => w.Name);

    private static UserResponse ToResponse(User user, bool isSystemAdmin, IEnumerable<WorkspaceMember> roles, Dictionary<Guid, string> names,
        Dictionary<Guid, string> roleNames) =>
        new(user.Id, user.Email!, isSystemAdmin,
            roles.Where(r => names.ContainsKey(r.WorkspaceId))
                .Select(r => new UserWorkspaceRoleResponse(r.WorkspaceId, names[r.WorkspaceId], roleNames[r.RoleId]))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            user.CreatedAt, user.LockedAt, user.TwoFactorEnabled);
}
