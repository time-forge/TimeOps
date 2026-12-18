using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth.Validators;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Users.Validators;

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        // Shown in lists and the audit: a format check alone accepts U+202E or NUL around the '@' (SEC-54).
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress().SafeName();
        // The full password policy (digit, case, symbol) is Identity's; this keeps the obvious cases in one response.
        RuleFor(x => x.Password).NotEmpty().MinimumLength(AuthValidation.PasswordMinLength);
        Include(new UserRolesValidator());
    }
}
