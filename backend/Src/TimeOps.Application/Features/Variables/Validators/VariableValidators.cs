using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Secrets.Validators;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.Variables.Validators;

internal static class VariableValidation
{
    private const string NameMessage =
        "Use letters, digits, '_', '-', '.' or spaces, starting with a letter; it is saved as UPPER_SNAKE_CASE (at most 100 characters).";
    private const string EmptyValueMessage = "Enter a value.";
    private const string ControlMessage = "The value cannot contain control characters other than tab and line feed (no carriage return).";
    private const string ReferenceMessage =
        "A variable cannot contain ${{. To combine it with a secret, write both references in a Secret's stringData.";

    public static IRuleBuilderOptions<T, string?> VariableName<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(name => SecretNames.Normalize(name) is not null).WithMessage(NameMessage);

    /// <summary>The size first: each rule then says what is wrong with a value the one before accepts.</summary>
    public static IRuleBuilderOptions<T, string?> VariableValue<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(value => !string.IsNullOrEmpty(value)).WithMessage(EmptyValueMessage)
            .MaxUtf8Bytes(WorkspaceVariable.ValueMaxBytes)
            .Must(WorkspaceVariable.IsStorable).WithMessage(ControlMessage)
            .Must(value => !value!.Contains(SecretPlaceholders.Open, StringComparison.Ordinal)).WithMessage(ReferenceMessage);
}

public sealed class CreateVariableRequestValidator : AbstractValidator<CreateVariableRequest>
{
    public CreateVariableRequestValidator()
    {
        RuleFor(x => (string?)x.Name).VariableName().OverridePropertyName(nameof(CreateVariableRequest.Name));
        RuleFor(x => (string?)x.Value).VariableValue().OverridePropertyName(nameof(CreateVariableRequest.Value));
        RuleFor(x => x.Description).MaximumLength(WorkspaceVariable.DescriptionMaxLength).SafeDescription();
    }
}

public sealed class UpdateVariableRequestValidator : AbstractValidator<UpdateVariableRequest>
{
    public UpdateVariableRequestValidator()
    {
        When(x => x.Value is not null, () => RuleFor(x => x.Value).VariableValue());
        RuleFor(x => x.Description).MaximumLength(WorkspaceVariable.DescriptionMaxLength).SafeDescription();
    }
}

public sealed class ApplyVariableRequestValidator : AbstractValidator<ApplyVariableRequest>
{
    private const string EmptyMessage = "Select at least one application.";

    public ApplyVariableRequestValidator()
    {
        RuleFor(x => x.AppIds).Must(ids => ids is { Count: > 0 }).WithMessage(EmptyMessage)
            .Must(ids => ids is null || ids.Count <= ApplySecretRequestValidator.MaxApps)
            .WithMessage($"Select at most {ApplySecretRequestValidator.MaxApps} applications.");
    }
}
