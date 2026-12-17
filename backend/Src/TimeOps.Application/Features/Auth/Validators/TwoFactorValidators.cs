using FluentValidation;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth.Validators;

/// <summary>Bounds only: whether a code is right is the service's answer.</summary>
public static class TwoFactorValidation
{
    /// <summary>Room for spaces around and inside a code.</summary>
    public const int CodeMaxLength = 32;

    public const string OneOfMessage = "Send either a code or a recovery code, not both.";
}

public sealed class ConfirmTwoFactorRequestValidator : AbstractValidator<ConfirmTwoFactorRequest>
{
    public ConfirmTwoFactorRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.Code).MaximumLength(TwoFactorValidation.CodeMaxLength);
        RuleFor(x => x.RecoveryCode).MaximumLength(TwoFactorValidation.CodeMaxLength)
            .Empty().When(x => !string.IsNullOrWhiteSpace(x.Code), ApplyConditionTo.CurrentValidator)
            .WithMessage(TwoFactorValidation.OneOfMessage);
    }
}

public sealed class EnableTwoFactorRequestValidator : AbstractValidator<EnableTwoFactorRequest>
{
    public EnableTwoFactorRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(TwoFactorValidation.CodeMaxLength);
    }
}
