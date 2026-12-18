using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ApiTokens.Validators;

public sealed class CreateApiTokenRequestValidator : AbstractValidator<CreateApiTokenRequest>
{
    public static readonly string ScopeMessage = $"Choose scopes from: {string.Join(", ", ApiTokenScopes.Offered)}.";
    public static readonly string ExpiryMessage = $"Choose {string.Join(", ", ApiToken.ExpiryDayChoices)} days.";
    public const string WorkspacesMessage = "Select at least one workspace, or all workspaces.";
    public const string AllWithIdsMessage = "A token for all workspaces lists no workspace.";

    public CreateApiTokenRequestValidator()
    {
        RuleFor(x => x.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Name is required.")
            .Must(n => n is null || n.Trim().Length <= ApiToken.NameMaxLength)
            .WithMessage($"Name must be at most {ApiToken.NameMaxLength} characters.")
            .SafeName();
        RuleFor(x => x.Scopes).NotEmpty().WithMessage(ScopeMessage)
            .Must(s => s is null || s.All(ApiTokenScopes.IsOffered)).WithMessage(ScopeMessage);
        RuleFor(x => x.ExpiresInDays).Must(d => ApiToken.ExpiryDayChoices.Contains(d)).WithMessage(ExpiryMessage);
        RuleFor(x => x.WorkspaceIds).NotEmpty().When(x => !x.AllWorkspaces).WithMessage(WorkspacesMessage);
        RuleFor(x => x.WorkspaceIds).Empty().When(x => x.AllWorkspaces).WithMessage(AllWithIdsMessage);
        RuleForEach(x => x.WorkspaceIds).NotEmpty();
    }
}
