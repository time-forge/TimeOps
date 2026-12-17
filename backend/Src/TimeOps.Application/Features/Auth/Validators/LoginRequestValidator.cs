using FluentValidation;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth.Validators;

/// <summary>Only presence and bounds: a malformed email simply fails as invalid credentials.</summary>
public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength);
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.Code).MaximumLength(TwoFactorValidation.CodeMaxLength);
        RuleFor(x => x.RecoveryCode).MaximumLength(TwoFactorValidation.CodeMaxLength)
            .Empty().When(x => !string.IsNullOrWhiteSpace(x.Code), ApplyConditionTo.CurrentValidator)
            .WithMessage(TwoFactorValidation.OneOfMessage);
    }
}
