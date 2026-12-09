using FluentValidation;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;

namespace TimeOps.Application.Features.Docker.Validators;

public sealed class DockerVolumeListRequestValidator : AbstractValidator<DockerVolumeListRequest>
{
    private const string ProjectMessage = "Use a compose project name (an application name: lowercase letters, digits, '-').";

    public DockerVolumeListRequestValidator()
    {
        // No project = every volume of the host.
        RuleFor(x => x.Project).MaximumLength(ComposeProject.NameMaxLength).Must(ComposeProject.IsValidName).WithMessage(ProjectMessage)
            .When(x => x.Project is not null);
    }
}

public sealed class DeleteDockerVolumeRequestValidator : AbstractValidator<DeleteDockerVolumeRequest>
{
    private const string NameMessage = "Use a volume name (letters, digits, '_', '.', '-').";

    public DeleteDockerVolumeRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(VolumeRef.MaxLength).Must(VolumeRef.IsValid).WithMessage(NameMessage);
    }
}
