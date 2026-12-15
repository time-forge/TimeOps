using FluentValidation;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth.Validators;

/// <summary>Presence and bounds; the full password policy is Identity's (checked by the service).</summary>
public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public const string SamePasswordMessage = "Choose a password different from the current one.";

    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(AuthValidation.PasswordMinLength)
            .NotEqual(x => x.CurrentPassword).WithMessage(SamePasswordMessage);
    }
}
