using FluentValidation;
using TimeOps.Contracts.Settings;

namespace TimeOps.Application.Features.Settings.Validators;

public sealed class UpdateNavigationSettingsValidator : AbstractValidator<UpdateNavigationSettingsRequest>
{
    public UpdateNavigationSettingsValidator()
    {
        RuleFor(x => x.RuntimeMode).IsInEnum();
    }
}
