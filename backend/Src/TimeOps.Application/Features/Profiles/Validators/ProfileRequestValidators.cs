using FluentValidation;
using TimeOps.Contracts.Profiles;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Profiles.Validators;

public sealed class CreateProfileRequestValidator : AbstractValidator<CreateProfileRequest>
{
    public CreateProfileRequestValidator()
    {
        RuleFor(x => x.Yaml).NotEmpty().MaximumLength(ProvisionProfile.YamlMaxLength);
        RuleFor(x => x.SourceTemplate).MaximumLength(ProvisionProfile.SourceTemplateMaxLength);
    }
}

public sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator() => RuleFor(x => x.Yaml).NotEmpty().MaximumLength(ProvisionProfile.YamlMaxLength);
}
