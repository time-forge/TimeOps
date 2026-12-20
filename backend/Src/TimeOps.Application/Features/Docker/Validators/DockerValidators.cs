using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.Application.Features.Docker.Validators;

internal static class DockerValidation
{
    private const string NameMessage = "Use lowercase letters, digits and '-', starting and ending with a letter or digit (the compose project name).";
    private const string NotYamlMessage = "The compose file is not valid YAML: {0}";
    private const string NoServicesMessage = "The compose file needs a `services` mapping with at least one service.";
    private const string ServicesKey = "services";
    private const string ComposeProperty = "Compose";
    private const string VariableGroupIdsProperty = "VariableGroupIds";
    private static readonly string TooManyNamesMessage =
        $"Too many secret references: at most {App.MaxSecretNames} names and {App.SecretNamesJsonMaxLength} characters of names in all.";
    private static readonly string TooManyVariablesMessage =
        $"Too many variable references: at most {App.MaxSecretNames} names and {App.SecretNamesJsonMaxLength} characters of names in all.";

    public static void AppName<T>(AbstractValidator<T> v, Func<T, string?> name) =>
        v.RuleFor(x => name(x)).NotEmpty().MaximumLength(DockerApp.NameMaxLength)
            .Must(DockerApp.IsValidName).WithMessage(NameMessage).OverridePropertyName(nameof(CreateDockerAppRequest.Name));

    /// <summary>Resource limits: memory in MiB, CPU in millicores (two decimals in cores); null fields = no limit.</summary>
    public static void Limits<T>(AbstractValidator<T> v, Func<T, DockerResourceLimits?> limits)
    {
        v.RuleFor(x => limits(x)!.MemoryLimitMib)
            .Must(DockerApp.IsValidMemoryLimit)
            .When(x => limits(x) is not null)
            .WithMessage($"Must be between {DockerApp.MinMemoryLimitMib} and {DockerApp.MaxMemoryLimitMib} MiB (Docker accepts no less than {DockerApp.MinMemoryLimitMib} MiB).")
            .OverridePropertyName(LimitsMemoryProperty);
        v.RuleFor(x => limits(x)!.CpuLimitMillicores)
            .Must(DockerApp.IsValidCpuLimit)
            .When(x => limits(x) is not null)
            .WithMessage($"Must be between {DockerApp.MinCpuLimitMillicores} and {DockerApp.MaxCpuLimitMillicores} thousandths of a core, in steps of {DockerApp.CpuLimitStepMillicores} (0.01 core).")
            .OverridePropertyName(LimitsCpuProperty);
        v.RuleFor(x => limits(x)!.MemoryReservationMib)
            .Must((x, reservation) => DockerApp.IsValidMemoryLimit(reservation) && !(reservation > limits(x)!.MemoryLimitMib))
            .When(x => limits(x) is not null)
            .WithMessage($"Must be between {DockerApp.MinMemoryLimitMib} and {DockerApp.MaxMemoryLimitMib} MiB and not above the memory limit.")
            .OverridePropertyName(LimitsReservationProperty);
        v.RuleFor(x => limits(x)!.MemorySwapMib)
            .Must((x, swap) => DockerApp.IsValidSwap(swap) && (swap is null || limits(x)!.MemoryLimitMib is not null))
            .When(x => limits(x) is not null)
            .WithMessage($"Needs a memory limit; {DockerApp.UnlimitedSwap} (unlimited), or 0 (no swap) to {DockerApp.MaxMemoryLimitMib} MiB.")
            .OverridePropertyName(LimitsSwapProperty);
        v.RuleFor(x => limits(x)!.CpuShares)
            .Must(DockerApp.IsValidCpuShares)
            .When(x => limits(x) is not null)
            .WithMessage($"Must be between {DockerApp.MinCpuShares} and {DockerApp.MaxCpuShares} (the default is 1024).")
            .OverridePropertyName(LimitsSharesProperty);
        v.RuleFor(x => limits(x)!.Cpuset)
            .Must(DockerApp.IsValidCpuset)
            .When(x => limits(x) is not null)
            .WithMessage($"Must list cores like 0-3,5 (numbers and ascending ranges, comma separated, at most {DockerApp.CpusetMaxLength} characters).")
            .OverridePropertyName(LimitsCpusetProperty);
    }

    private const string LimitsPrefix = nameof(CreateDockerAppRequest.Limits) + ".";
    private const string LimitsMemoryProperty = LimitsPrefix + nameof(DockerResourceLimits.MemoryLimitMib);
    private const string LimitsCpuProperty = LimitsPrefix + nameof(DockerResourceLimits.CpuLimitMillicores);
    private const string LimitsReservationProperty = LimitsPrefix + nameof(DockerResourceLimits.MemoryReservationMib);
    private const string LimitsSwapProperty = LimitsPrefix + nameof(DockerResourceLimits.MemorySwapMib);
    private const string LimitsSharesProperty = LimitsPrefix + nameof(DockerResourceLimits.CpuShares);
    private const string LimitsCpusetProperty = LimitsPrefix + nameof(DockerResourceLimits.Cpuset);

    public static void Timeout<T>(AbstractValidator<T> v, Func<T, int?> timeout) =>
        v.RuleFor(x => timeout(x)).InclusiveBetween(DockerApp.MinTimeoutSeconds, DockerApp.MaxTimeoutSeconds)
            .OverridePropertyName(nameof(CreateDockerAppRequest.TimeoutSeconds));

    /// <summary>Size first, then a YAML mapping with a non-empty <c>services</c> mapping; <c>compose config</c> checks the rest in a plan.</summary>
    public static void Compose<T>(AbstractValidator<T> v, Func<T, string?> compose)
    {
        v.RuleFor(x => compose(x)).NotEmpty().MaxUtf8Bytes(DockerApp.ComposeMaxBytes).OverridePropertyName(ComposeProperty)
            .DependentRules(() => v.RuleFor(x => compose(x)).Custom((text, context) =>
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                var problem = Problem(text);
                if (problem is not null)
                {
                    context.AddFailure(ComposeProperty, problem);
                    return;
                }
                // ${{ secrets.NAME }} and ${{ vars.NAME }} in string values only (same rules as Helm values): wrong spellings, keys.
                var scan = SecretPlaceholders.ScanValues(text);
                foreach (var issue in scan.Issues) context.AddFailure(ComposeProperty, $"{issue.Path}: {issue.Message}");
                if (!App.FitsSecretNames(scan.Names)) context.AddFailure(ComposeProperty, TooManyNamesMessage);
                if (!App.FitsSecretNames(scan.Variables)) context.AddFailure(ComposeProperty, TooManyVariablesMessage);
            }));
    }

    /// <summary>Optional ordered group ids: 1 to <see cref="App.MaxVariableGroups"/>, no empty id, no repeat.</summary>
    public static void VariableGroups<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<Guid>?> groupIds) =>
        v.RuleFor(x => groupIds(x))
            .Must(ids => ids is null || ids.Count is > 0 and <= App.MaxVariableGroups)
            .WithMessage($"Attach between 1 and {App.MaxVariableGroups} variable groups.")
            .Must(ids => ids is null || (ids.All(id => id != Guid.Empty) && ids.Distinct().Count() == ids.Count))
            .WithMessage("Attach each variable group once.")
            .OverridePropertyName(VariableGroupIdsProperty);

    private static string? Problem(string text)
    {
        try
        {
            var stream = YamlLimits.Load(text);
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) return NoServicesMessage;
            return root.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var services) && services is YamlMappingNode { Children.Count: > 0 }
                ? null
                : NoServicesMessage;
        }
        catch (YamlException error)
        {
            // Position only: the parser's message may quote the text.
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, NotYamlMessage,
                $"line {error.Start.Line}, column {error.Start.Column}");
        }
    }
}

public sealed class CreateDockerHostRequestValidator : AbstractValidator<CreateDockerHostRequest>
{
    public CreateDockerHostRequestValidator()
    {
        RuleFor(x => x.ServerId).NotEmpty();
        RuleFor(x => x.Name).MaximumLength(DockerHost.NameMaxLength).SafeName();
    }
}

public sealed class CreateDockerAppRequestValidator : AbstractValidator<CreateDockerAppRequest>
{
    public CreateDockerAppRequestValidator()
    {
        RuleFor(x => x.DockerHostId).NotEmpty();
        DockerValidation.AppName(this, x => x.Name);
        RuleFor(x => x.Compose).Must((r, compose) => (compose is null) != (r.Template is null))
            .WithMessage("Send either a compose file or a template, not both.");
        RuleFor(x => x.Template).MaximumLength(DockerApp.TemplateMaxLength);
        When(x => x.Compose is not null, () => DockerValidation.Compose(this, x => x.Compose));
        DockerValidation.Timeout(this, x => x.TimeoutSeconds);
        DockerValidation.VariableGroups(this, x => x.VariableGroupIds);
        DockerValidation.Limits(this, x => x.Limits);
    }
}

public sealed class UpdateDockerAppRequestValidator : AbstractValidator<UpdateDockerAppRequest>
{
    public UpdateDockerAppRequestValidator()
    {
        RuleFor(x => x.Compose).Must((r, compose) => compose is not null || r.Inputs is not null)
            .WithMessage("Send the compose file (compose applications) or the inputs (template applications).");
        When(x => x.Compose is not null, () => DockerValidation.Compose(this, x => x.Compose));
        DockerValidation.Timeout(this, x => x.TimeoutSeconds);
        DockerValidation.VariableGroups(this, x => x.VariableGroupIds);
        DockerValidation.Limits(this, x => x.Limits);
    }
}

public sealed class DockerAppListRequestValidator : AbstractValidator<DockerAppListRequest>
{
    public DockerAppListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(Paging.SearchMaxLength);
    }
}

public sealed class StartDockerAppRunRequestValidator : AbstractValidator<StartDockerAppRunRequest>
{
    public StartDockerAppRunRequestValidator() => RuleFor(x => x.Mode).IsInEnum();
}

public sealed class DockerAppRunListRequestValidator : AbstractValidator<DockerAppRunListRequest>
{
    private static readonly string InvalidStatusMessage =
        $"Status must be one of: {string.Join(", ", Enum.GetNames<RunStatus>().Select(n => n.ToLowerInvariant()))}.";
    private static readonly string InvalidModeMessage =
        $"Mode must be one of: {string.Join(", ", Enum.GetNames<DockerAppRunMode>().Select(n => n.ToLowerInvariant()))}.";

    public DockerAppRunListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Status).Must((r, _) => r.ParsedStatus is not null).When(x => !string.IsNullOrEmpty(x.Status)).WithMessage(InvalidStatusMessage);
        RuleFor(x => x.Mode).Must((r, _) => r.ParsedMode is not null).When(x => !string.IsNullOrEmpty(x.Mode)).WithMessage(InvalidModeMessage);
    }
}
