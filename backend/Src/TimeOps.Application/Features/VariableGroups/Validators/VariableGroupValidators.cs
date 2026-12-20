using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.VariableGroups.Validators;

internal static class VariableGroupValidation
{
    private const string NameMessage =
        "Use lowercase letters, digits and '-', starting and ending with a letter or digit (at most 63 characters), e.g. production.";
    private const string PatternMessage =
        "Use a namespace name (lowercase letters, digits, '-') where '*' matches anything, e.g. *-prd, team-* or * (at most 63 characters).";
    private const string ClusterMessage = "Choose a cluster, or leave it empty for any cluster.";

    public static void Scopes<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<VariableGroupScopeRequest>?> scopes)
    {
        v.RuleFor(x => scopes(x)).Must(s => s is null || s.Count <= VariableGroup.MaxScopes)
            .WithMessage($"At most {VariableGroup.MaxScopes} scopes.").OverridePropertyName(nameof(CreateVariableGroupRequest.Scopes));
        v.RuleForEach(x => scopes(x) ?? Array.Empty<VariableGroupScopeRequest>()).ChildRules(scope =>
        {
            scope.RuleFor(s => s.NamespacePattern).Must(NamespacePatterns.IsValid).WithMessage(PatternMessage);
            scope.RuleFor(s => s.ClusterId).Must(id => id != Guid.Empty).WithMessage(ClusterMessage);
        }).OverridePropertyName(nameof(CreateVariableGroupRequest.Scopes));
    }

    public static IRuleBuilderOptions<T, string> GroupName<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(VariableGroup.IsValidName).WithMessage(NameMessage);
}

public sealed class CreateVariableGroupRequestValidator : AbstractValidator<CreateVariableGroupRequest>
{
    public CreateVariableGroupRequestValidator()
    {
        RuleFor(x => x.Name).GroupName();
        RuleFor(x => x.Description).MaximumLength(VariableGroup.DescriptionMaxLength).SafeDescription();
        VariableGroupValidation.Scopes(this, x => x.Scopes);
    }
}

public sealed class UpdateVariableGroupRequestValidator : AbstractValidator<UpdateVariableGroupRequest>
{
    public UpdateVariableGroupRequestValidator()
    {
        RuleFor(x => x.Description).MaximumLength(VariableGroup.DescriptionMaxLength).SafeDescription();
        VariableGroupValidation.Scopes(this, x => x.Scopes);
    }
}
