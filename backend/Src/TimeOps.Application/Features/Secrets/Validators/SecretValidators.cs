using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.Secrets.Validators;

internal static class SecretValidation
{
    private const string NameMessage =
        "Use letters, digits, '_', '-', '.' or spaces, starting with a letter; it is saved as UPPER_SNAKE_CASE (at most 100 characters).";
    private const string EmptyValueMessage = "Enter a value.";

    public static IRuleBuilderOptions<T, string?> SecretName<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(name => SecretNames.Normalize(name) is not null).WithMessage(NameMessage);

    public static IRuleBuilderOptions<T, string?> SecretValue<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(value => !string.IsNullOrEmpty(value)).WithMessage(EmptyValueMessage).MaxUtf8Bytes(WorkspaceSecret.ValueMaxBytes);
}

public sealed class CreateSecretRequestValidator : AbstractValidator<CreateSecretRequest>
{
    public CreateSecretRequestValidator()
    {
        RuleFor(x => (string?)x.Name).SecretName().OverridePropertyName(nameof(CreateSecretRequest.Name));
        RuleFor(x => (string?)x.Value).SecretValue().OverridePropertyName(nameof(CreateSecretRequest.Value));
        RuleFor(x => x.Description).MaximumLength(WorkspaceSecret.DescriptionMaxLength).SafeDescription();
    }
}

public sealed class UpdateSecretRequestValidator : AbstractValidator<UpdateSecretRequest>
{
    public UpdateSecretRequestValidator()
    {
        When(x => x.Value is not null, () => RuleFor(x => x.Value).SecretValue());
        RuleFor(x => x.Description).MaximumLength(WorkspaceSecret.DescriptionMaxLength).SafeDescription();
    }
}

public sealed class ApplySecretRequestValidator : AbstractValidator<ApplySecretRequest>
{
    public const int MaxApps = 100;
    private const string EmptyMessage = "Select at least one application.";

    public ApplySecretRequestValidator()
    {
        RuleFor(x => x.AppIds).NotNull().WithMessage(EmptyMessage)
            .Must(ids => ids is { Count: > 0 }).WithMessage(EmptyMessage)
            .Must(ids => ids is null || ids.Count <= MaxApps).WithMessage($"Select at most {MaxApps} applications.");
    }
}
