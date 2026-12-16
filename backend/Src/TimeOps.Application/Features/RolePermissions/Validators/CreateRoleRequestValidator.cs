using FluentValidation;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.RolePermissions.Validators;

public sealed class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    private static readonly string NameMessage =
        $"Use letters A to Z, with single spaces or hyphens between words, at most {Role.NameMaxLength} characters.";

    public CreateRoleRequestValidator() =>
        RuleFor(x => x.Name).Must(n => n is not null && Role.IsValidName(n.Trim())).WithMessage(NameMessage);
}
