using FluentValidation;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth.Validators;

/// <summary>Presence and bounds; the full password policy is Identity's (checked by the service).</summary>
public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(AuthValidation.PasswordMinLength);
    }
}
