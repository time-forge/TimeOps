using FluentValidation;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Users.Validators;

/// <summary>The role rules shared by create and update.</summary>
internal sealed class UserRolesValidator : AbstractValidator<IUserRolesRequest>
{
    private const string RoleRequiredMessage = "Make the user a system admin, or give it a role in at least one workspace.";
    private const string SystemAdminMessage = "A system admin is an admin in every workspace: send no workspace roles.";
    private const string DuplicateMessage = "A user has one role per workspace.";
    private static readonly string RoleMessage = $"The role must be one of: {string.Join(", ", WorkspaceRoles.All)}.";

    public UserRolesValidator()
    {
        RuleFor(x => x.Workspaces).Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(w => w.Count == 0).When(x => x.IsSystemAdmin, ApplyConditionTo.CurrentValidator).WithMessage(SystemAdminMessage)
            .Must(w => w.Count > 0).When(x => !x.IsSystemAdmin, ApplyConditionTo.CurrentValidator).WithMessage(RoleRequiredMessage)
            .Must(w => w.All(r => r is not null && WorkspaceRoles.All.Contains(r.Role))).WithMessage(RoleMessage)
            .Must(w => w.DistinctBy(r => r.WorkspaceId).Count() == w.Count).WithMessage(DuplicateMessage);
    }
}

public sealed class UpdateUserRolesRequestValidator : AbstractValidator<UpdateUserRolesRequest>
{
    public UpdateUserRolesRequestValidator() => Include(new UserRolesValidator());
}
