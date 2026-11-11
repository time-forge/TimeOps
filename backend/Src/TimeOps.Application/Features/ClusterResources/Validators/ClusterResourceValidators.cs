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
