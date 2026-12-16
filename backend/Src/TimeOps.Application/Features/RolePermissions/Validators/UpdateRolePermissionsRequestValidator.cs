using FluentValidation;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.RolePermissions.Validators;

public sealed class UpdateRolePermissionsRequestValidator : AbstractValidator<UpdateRolePermissionsRequest>
{
    private const string DuplicateMessage = "Send each permission once.";
    private static readonly string UnknownMessage = $"The permissions must be among: {string.Join(", ", Permissions.All)}.";

    public UpdateRolePermissionsRequestValidator() =>
        RuleFor(x => x.Permissions).Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(p => p.All(Permissions.IsKnown)).WithMessage(UnknownMessage)
            .Must(p => p.Distinct().Count() == p.Count).WithMessage(DuplicateMessage);
}
