using FluentValidation;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth.Validators;

public sealed class UpdateTwoFactorRequirementValidator : AbstractValidator<UpdateTwoFactorRequirementRequest>
{
    public UpdateTwoFactorRequirementValidator()
    {
        RuleFor(x => x.RequiredFor).IsInEnum();
    }
}
