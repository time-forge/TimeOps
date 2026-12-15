using FluentValidation;
using TimeOps.Application.Features.Auth.Validators;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Users.Validators;

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        // The full password policy (digit, case, symbol) is Identity's; this keeps the obvious cases in one response.
        RuleFor(x => x.Password).NotEmpty().MinimumLength(AuthValidation.PasswordMinLength);
        Include(new UserRolesValidator());
    }
}
