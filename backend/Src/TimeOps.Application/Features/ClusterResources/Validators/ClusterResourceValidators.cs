using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Application.Features.ClusterResources.Validators;

/// <summary>Limits of the cluster resource requests.</summary>
public static class ClusterResourceLimits
{
    /// <summary>Edited YAML in UTF-8 bytes (the API server's own request limit is 3 MiB).</summary>
    public const int YamlMaxBytes = 1024 * 1024;
    public const int ResourceVersionMaxLength = 100;
    /// <summary>Kubernetes object-name limit (also names in routes and the namespace filter).</summary>
    public const int NameMaxLength = 253;
    /// <summary>30 days.</summary>
    public const int MaxSinceSeconds = 30 * 24 * 3600;
}

public sealed class ReplaceResourceRequestValidator : AbstractValidator<ReplaceResourceRequest>
{
    public ReplaceResourceRequestValidator()
    {
        RuleFor(x => x.Yaml).NotEmpty();
        RuleFor(x => (string?)x.Yaml).MaxUtf8Bytes(ClusterResourceLimits.YamlMaxBytes).OverridePropertyName(nameof(ReplaceResourceRequest.Yaml));
        RuleFor(x => x.ResourceVersion).NotEmpty().MaximumLength(ClusterResourceLimits.ResourceVersionMaxLength);
    }
}

public sealed class ScaleWorkloadRequestValidator : AbstractValidator<ScaleWorkloadRequest>
{
    public ScaleWorkloadRequestValidator() => RuleFor(x => x.Replicas).InclusiveBetween(0, WorkloadPatches.MaxReplicas);
}

public sealed class PodLogRequestValidator : AbstractValidator<PodLogRequest>
{
    public PodLogRequestValidator()
    {
        RuleFor(x => x.Container).MaximumLength(ClusterResourceLimits.NameMaxLength);
        RuleFor(x => x.TailLines).InclusiveBetween(1, PodLogs.MaxTailLines);
        RuleFor(x => x.SinceSeconds).InclusiveBetween(1, ClusterResourceLimits.MaxSinceSeconds);
    }
}

public sealed class UpdateSecretDataRequestValidator : AbstractValidator<UpdateSecretDataRequest>
{
    private const string KeyMessage = "Use letters, digits, '-', '_' and '.' only (at most 253).";
    private const string NoChangeMessage = "Set or remove at least one key.";
    private const string BothMessage = "A key cannot be set and removed at once.";
    private const string SizeMessage = "The values are larger than a Secret can hold (1 MiB).";

    public UpdateSecretDataRequestValidator()
    {
        RuleFor(x => x.ResourceVersion).NotEmpty().MaximumLength(ClusterResourceLimits.ResourceVersionMaxLength);
        RuleFor(x => x).Must(x => (x.Set?.Count ?? 0) + (x.Remove?.Count ?? 0) > 0).WithMessage(NoChangeMessage)
            .OverridePropertyName(nameof(UpdateSecretDataRequest.Set));
        RuleForEach(x => x.Set!.Keys).Must(SecretData.IsValidKey).WithMessage(KeyMessage).When(x => x.Set is not null)
            .OverridePropertyName(nameof(UpdateSecretDataRequest.Set));
        RuleForEach(x => x.Remove).Must(SecretData.IsValidKey).WithMessage(KeyMessage).When(x => x.Remove is not null);
        RuleFor(x => x).Must(x => x.Set is null || x.Remove is null || !x.Remove.Any(x.Set.ContainsKey)).WithMessage(BothMessage)
            .OverridePropertyName(nameof(UpdateSecretDataRequest.Remove));
        RuleFor(x => x.Set).Must(set => set is null || set.Sum(p => System.Text.Encoding.UTF8.GetByteCount(p.Key) + System.Text.Encoding.UTF8.GetByteCount(p.Value)) <= SecretData.MaxBytes)
            .WithMessage(SizeMessage);
    }
}

public sealed class UpdateConfigMapDataRequestValidator : AbstractValidator<UpdateConfigMapDataRequest>
{
    private const string KeyMessage = "Use letters, digits, '-', '_' and '.' only (at most 253).";
    private const string NoChangeMessage = "Set or remove at least one key.";
    private const string BothMessage = "A key cannot be set and removed at once.";
    private const string SizeMessage = "The values are larger than a ConfigMap can hold (1 MiB).";

    public UpdateConfigMapDataRequestValidator()
    {
        RuleFor(x => x.ResourceVersion).NotEmpty().MaximumLength(ClusterResourceLimits.ResourceVersionMaxLength);
        RuleFor(x => x).Must(x => (x.Set?.Count ?? 0) + (x.Remove?.Count ?? 0) > 0).WithMessage(NoChangeMessage)
            .OverridePropertyName(nameof(UpdateConfigMapDataRequest.Set));
        RuleForEach(x => x.Set!.Keys).Must(ConfigMapData.IsValidKey).WithMessage(KeyMessage).When(x => x.Set is not null)
            .OverridePropertyName(nameof(UpdateConfigMapDataRequest.Set));
        RuleForEach(x => x.Remove).Must(ConfigMapData.IsValidKey).WithMessage(KeyMessage).When(x => x.Remove is not null);
        RuleFor(x => x).Must(x => x.Set is null || x.Remove is null || !x.Remove.Any(x.Set.ContainsKey)).WithMessage(BothMessage)
            .OverridePropertyName(nameof(UpdateConfigMapDataRequest.Remove));
        RuleFor(x => x.Set).Must(set => set is null || set.Sum(p => System.Text.Encoding.UTF8.GetByteCount(p.Key) + System.Text.Encoding.UTF8.GetByteCount(p.Value)) <= ConfigMapData.MaxBytes)
            .WithMessage(SizeMessage);
    }
}
