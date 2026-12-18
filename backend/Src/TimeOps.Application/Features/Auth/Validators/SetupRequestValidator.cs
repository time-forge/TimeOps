using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth.Validators;

public sealed class SetupRequestValidator : AbstractValidator<SetupRequest>
{
    public SetupRequestValidator()
    {
        // Shown in lists and the audit: a format check alone accepts U+202E or NUL around the '@' (SEC-54).
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress().SafeName();
        // The full password policy (digit, case, symbol) is Identity's; this keeps the obvious cases in one response.
        RuleFor(x => x.Password).NotEmpty().MinimumLength(AuthValidation.PasswordMinLength);
    }
}

public static class AuthValidation
{
    /// <summary>Same value as the Identity option (Infra <c>IdentitySetup.PasswordMinLength</c>).</summary>
    public const int PasswordMinLength = 8;
}
