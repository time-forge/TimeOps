using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.SecretGroups;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.SecretGroups.Validators;

internal static class SecretGroupValidation
{
    private const string NameMessage =
        "Use lowercase letters, digits and '-', starting and ending with a letter or digit (at most 63 characters), e.g. production.";
    private const string PatternMessage =
        "Use a namespace name (lowercase letters, digits, '-') where '*' matches anything, e.g. *-prd, team-* or * (at most 63 characters).";
    private const string ClusterMessage = "Choose a cluster, or leave it empty for any cluster.";

    public static void Scopes<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<SecretGroupScopeRequest>?> scopes)
    {
        v.RuleFor(x => scopes(x)).Must(s => s is null || s.Count <= SecretGroup.MaxScopes)
            .WithMessage($"At most {SecretGroup.MaxScopes} scopes.").OverridePropertyName(nameof(CreateSecretGroupRequest.Scopes));
        v.RuleForEach(x => scopes(x) ?? Array.Empty<SecretGroupScopeRequest>()).ChildRules(scope =>
        {
            scope.RuleFor(s => s.NamespacePattern).Must(NamespacePatterns.IsValid).WithMessage(PatternMessage);
            scope.RuleFor(s => s.ClusterId).Must(id => id != Guid.Empty).WithMessage(ClusterMessage);
        }).OverridePropertyName(nameof(CreateSecretGroupRequest.Scopes));
    }

    public static IRuleBuilderOptions<T, string> GroupName<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(SecretGroup.IsValidName).WithMessage(NameMessage);
}

public sealed class CreateSecretGroupRequestValidator : AbstractValidator<CreateSecretGroupRequest>
{
    public CreateSecretGroupRequestValidator()
    {
        RuleFor(x => x.Name).GroupName();
        RuleFor(x => x.Description).MaximumLength(SecretGroup.DescriptionMaxLength).SafeDescription();
        SecretGroupValidation.Scopes(this, x => x.Scopes);
    }
}

public sealed class UpdateSecretGroupRequestValidator : AbstractValidator<UpdateSecretGroupRequest>
{
    public UpdateSecretGroupRequestValidator()
    {
        RuleFor(x => x.Description).MaximumLength(SecretGroup.DescriptionMaxLength).SafeDescription();
        SecretGroupValidation.Scopes(this, x => x.Scopes);
    }
}
