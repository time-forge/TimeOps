using FluentValidation;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;

namespace TimeOps.Application.Features.Docker.Validators;

public sealed class DockerContainerLogRequestValidator : AbstractValidator<DockerContainerLogRequest>
{
    /// <summary>30 days: older log lines are rarely kept anyway.</summary>
    public const int MaxSinceSeconds = 30 * 24 * 3600;

    private const string ContainerMessage = "Use a container name or id (letters, digits, '_', '.', '-').";

    public DockerContainerLogRequestValidator()
    {
        RuleFor(x => x.Container).NotEmpty().MaximumLength(ContainerRef.MaxLength).Must(ContainerRef.IsValid).WithMessage(ContainerMessage);
        RuleFor(x => x.TailLines).InclusiveBetween(1, DockerClient.MaxTailLines);
        RuleFor(x => x.SinceSeconds).InclusiveBetween(1, MaxSinceSeconds);
    }
}
