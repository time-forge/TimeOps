using FluentValidation;
using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Environments.Validators;

internal static class EnvironmentValidation
{
    public const string NameMessage = "Enter a name of at most 100 characters.";
    public const string PatternMessage = "Use a namespace name where '*' stands for any characters, e.g. prd-* or *.";
    public const string ColorMessage = "Pick a colour: muted, info, success, warning, danger or #rrggbb.";
    public const string ClusterMessage = "Choose a cluster, or none for any cluster.";

    public static void Fields<T>(AbstractValidator<T> v, Func<T, string> name, Func<T, string?> description, Func<T, string?> color,
        Func<T, IReadOnlyList<EnvironmentRuleRequest>?> rules)
    {
        v.RuleFor(x => name(x)).Must(n => !string.IsNullOrWhiteSpace(n) && n.Trim().Length <= AppEnvironment.NameMaxLength)
            .WithMessage(NameMessage).OverridePropertyName(nameof(CreateEnvironmentRequest.Name));
        v.RuleFor(x => description(x)).MaximumLength(AppEnvironment.DescriptionMaxLength)
            .OverridePropertyName(nameof(CreateEnvironmentRequest.Description));
        v.RuleFor(x => color(x)).Must(c => c is null || EnvironmentColors.IsValid(EnvironmentColors.Normalize(c)))
            .WithMessage(ColorMessage).OverridePropertyName(nameof(CreateEnvironmentRequest.Color));
        v.RuleFor(x => rules(x)).Must(r => r is null || r.Count <= AppEnvironment.MaxRules)
            .WithMessage($"At most {AppEnvironment.MaxRules} rules.").OverridePropertyName(nameof(CreateEnvironmentRequest.Rules));
        v.RuleForEach(x => rules(x) ?? Array.Empty<EnvironmentRuleRequest>()).ChildRules(rule =>
        {
            rule.RuleFor(r => r.NamespacePattern).Must(NamespacePatterns.IsValid).WithMessage(PatternMessage);
            rule.RuleFor(r => r.ClusterId).Must(id => id != Guid.Empty).WithMessage(ClusterMessage);
            rule.RuleFor(r => r.Mode).IsInEnum();
        }).OverridePropertyName(nameof(CreateEnvironmentRequest.Rules));
    }
}

public sealed class CreateEnvironmentRequestValidator : AbstractValidator<CreateEnvironmentRequest>
{
    public CreateEnvironmentRequestValidator() =>
        EnvironmentValidation.Fields(this, x => x.Name, x => x.Description, x => x.Color, x => x.Rules);
}

public sealed class UpdateEnvironmentRequestValidator : AbstractValidator<UpdateEnvironmentRequest>
{
    public UpdateEnvironmentRequestValidator() =>
        EnvironmentValidation.Fields(this, x => x.Name, x => x.Description, x => x.Color, x => x.Rules);
}

public sealed class ReorderEnvironmentsRequestValidator : AbstractValidator<ReorderEnvironmentsRequest>
{
    public ReorderEnvironmentsRequestValidator() => RuleFor(x => x.Ids).NotNull();
}
