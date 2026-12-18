using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Workspaces.Validators;

public sealed class CreateWorkspaceValidator : AbstractValidator<CreateWorkspaceRequest>
{
    public CreateWorkspaceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Workspace.NameMaxLength).SafeName();
        RuleFor(x => x.Slug!)
            .Must(slug => Workspace.IsValidSlug(slug.Trim().ToLowerInvariant()))
            .WithMessage(WorkspaceValidation.SlugMessage)
            .When(x => !string.IsNullOrWhiteSpace(x.Slug));
        RuleFor(x => x.Description).MaximumLength(Workspace.DescriptionMaxLength).SafeDescription();
    }
}

internal static class WorkspaceValidation
{
    public static readonly string SlugMessage =
        $"Slug must start with a letter, contain only lowercase letters, digits and hyphens, not end with a hyphen, and be at most {Workspace.SlugMaxLength} characters.";
}
