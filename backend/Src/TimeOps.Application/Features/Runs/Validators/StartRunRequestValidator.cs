using System.Text.Json;
using FluentValidation;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Runs.Validators;

public sealed class StartRunRequestValidator : AbstractValidator<StartRunRequest>
{
    public const int MaxInputs = 32;
    public const int InputNameMaxLength = 64;
    /// <summary>Values travel inside the remote script; keep them well below shell/argument limits.</summary>
    public const int InputValueMaxLength = 4000;

    public StartRunRequestValidator()
    {
        RuleFor(x => x.Yaml).NotEmpty().MaximumLength(ProvisionRun.ProfileYamlMaxLength);
        RuleFor(x => x.Template).MaximumLength(ProvisionRun.SourceTemplateMaxLength);
        RuleFor(x => x.Inputs!)
            .Must(i => i.Count <= MaxInputs).WithMessage($"At most {MaxInputs} inputs.")
            .Must(i => i.All(kv => kv.Key.Length <= InputNameMaxLength && kv.Value.Length <= InputValueMaxLength))
            .WithMessage($"Input names are at most {InputNameMaxLength} and values at most {InputValueMaxLength} characters.")
            .Must(i => JsonSerializer.Serialize(i).Length <= ProvisionRun.InputsJsonMaxLength)
            .WithMessage($"All inputs together must stay under {ProvisionRun.InputsJsonMaxLength} characters.")
            .When(x => x.Inputs is not null);
    }
}
