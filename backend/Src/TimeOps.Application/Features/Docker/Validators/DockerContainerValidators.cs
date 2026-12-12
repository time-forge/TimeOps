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

public sealed class DockerContainerActionRequestValidator : AbstractValidator<DockerContainerActionRequest>
{
    /// <summary>An application's containers fit easily; a page never sends more at once.</summary>
    public const int MaxContainers = 50;

    private const string ContainerMessage = "Use container names or ids (letters, digits, '_', '.', '-').";

    public DockerContainerActionRequestValidator()
    {
        RuleFor(x => x.Action).IsInEnum();
        RuleFor(x => x.Containers).NotEmpty().Must(c => c.Count <= MaxContainers).WithMessage($"At most {MaxContainers} containers at once.");
        RuleForEach(x => x.Containers).NotEmpty().MaximumLength(ContainerRef.MaxLength).Must(ContainerRef.IsValid).WithMessage(ContainerMessage);
    }
}

public sealed class DeleteDockerContainerRequestValidator : AbstractValidator<DeleteDockerContainerRequest>
{
    private const string ContainerMessage = "Use a container name or id (letters, digits, '_', '.', '-').";

    public DeleteDockerContainerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ContainerRef.MaxLength).Must(ContainerRef.IsValid).WithMessage(ContainerMessage);
    }
}

public sealed class GetDockerContainerRequestValidator : AbstractValidator<GetDockerContainerRequest>
{
    private const string ContainerMessage = "Use a container name or id (letters, digits, '_', '.', '-').";

    public GetDockerContainerRequestValidator()
    {
        RuleFor(x => x.Container).NotEmpty().MaximumLength(ContainerRef.MaxLength).Must(ContainerRef.IsValid).WithMessage(ContainerMessage);
    }
}

public sealed class DeleteDockerImageRequestValidator : AbstractValidator<DeleteDockerImageRequest>
{
    private const string ImageMessage = "Use an image id (sha256: and 64 hexadecimal digits).";

    public DeleteDockerImageRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(ImageRef.IsValid).WithMessage(ImageMessage);
    }
}

public sealed class GetDockerImageRequestValidator : AbstractValidator<GetDockerImageRequest>
{
    private const string ImageMessage = "Use an image id (sha256: and 64 hexadecimal digits).";

    public GetDockerImageRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(ImageRef.IsValid).WithMessage(ImageMessage);
    }
}

public sealed class DockerImageTagRequestValidator : AbstractValidator<DockerImageTagRequest>
{
    private const string ReferenceMessage =
        "Use name:tag (lower-case name, optionally with a registry host and port; tag letters, digits, '_', '.', '-'), e.g. shop/web:prod.";

    public DockerImageTagRequestValidator()
    {
        RuleFor(x => x.Reference).NotEmpty().MaximumLength(ImageTagRef.MaxLength).Must(ImageTagRef.IsValid).WithMessage(ReferenceMessage);
    }
}

public sealed class DeleteDockerNetworkRequestValidator : AbstractValidator<DeleteDockerNetworkRequest>
{
    private const string NetworkMessage = "Use a network id (12 to 64 lowercase hexadecimal digits).";

    public DeleteDockerNetworkRequestValidator()
    {
        RuleFor(x => x.Id).NotEmpty().Must(NetworkRef.IsValid).WithMessage(NetworkMessage);
    }
}
