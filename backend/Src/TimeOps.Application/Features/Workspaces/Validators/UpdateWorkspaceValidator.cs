using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Workspaces.Validators;

public sealed class UpdateWorkspaceValidator : AbstractValidator<UpdateWorkspaceRequest>
{
    public UpdateWorkspaceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Workspace.NameMaxLength).SafeName();
        RuleFor(x => x.Slug)
            .NotEmpty()
            .Must(slug => Workspace.IsValidSlug(slug.Trim().ToLowerInvariant()))
            .WithMessage(WorkspaceValidation.SlugMessage);
        RuleFor(x => x.Description).MaximumLength(Workspace.DescriptionMaxLength).SafeDescription();
    }
}
