using FluentValidation;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.RolePermissions.Validators;

internal static class RoleValidation
{
    private static readonly string NameMessage = $"Enter a name of at most {Role.NameMaxLength} characters.";

    public static void RoleName<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(n => !string.IsNullOrWhiteSpace(n) && n.Trim().Length <= Role.NameMaxLength && !n.Any(char.IsControl))
            .WithMessage(NameMessage);
}

public sealed class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleRequestValidator() => RuleFor(x => x.Name).RoleName();
}

public sealed class UpdateRoleRequestValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleRequestValidator() => RuleFor(x => x.Name).RoleName();
}
