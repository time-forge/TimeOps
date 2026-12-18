using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.SourceRepositories.Validators;

internal static class SourceRepositoryValidation
{
    public const string NameMessage =
        "Use lowercase letters, digits and '-', starting and ending with a letter or digit (at most 63 characters), e.g. platform-charts.";
    public const string UrlMessage = "Enter the repository's HTTPS URL, e.g. https://github.com/org/repo.git.";
    public const string RevisionMessage = "Enter a branch, tag or full commit SHA.";
    public const string CredentialMessage = "Choose a credential, or none for a public repository.";
    public const int RevisionMaxLength = 255;

    public static void Connection<T>(AbstractValidator<T> v, Func<T, string> url, Func<T, Guid?> credentialId)
    {
        v.RuleFor(x => url(x)).NotEmpty().WithMessage(UrlMessage).MaximumLength(SourceRepository.UrlMaxLength)
            .OverridePropertyName(nameof(CreateSourceRepositoryRequest.Url));
        v.RuleFor(x => credentialId(x)).Must(id => id != Guid.Empty).WithMessage(CredentialMessage)
            .OverridePropertyName(nameof(CreateSourceRepositoryRequest.CredentialId));
    }
}

public sealed class CreateSourceRepositoryRequestValidator : AbstractValidator<CreateSourceRepositoryRequest>
{
    public CreateSourceRepositoryRequestValidator()
    {
        RuleFor(x => x.Name).Must(SourceRepository.IsValidName).WithMessage(SourceRepositoryValidation.NameMessage);
        RuleFor(x => x.Description).MaximumLength(SourceRepository.DescriptionMaxLength).SafeDescription();
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.CredentialId);
    }
}

public sealed class UpdateSourceRepositoryRequestValidator : AbstractValidator<UpdateSourceRepositoryRequest>
{
    public UpdateSourceRepositoryRequestValidator()
    {
        RuleFor(x => x.Description).MaximumLength(SourceRepository.DescriptionMaxLength).SafeDescription();
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.CredentialId);
    }
}

public sealed class TestSourceRepositoryRequestValidator : AbstractValidator<TestSourceRepositoryRequest>
{
    public TestSourceRepositoryRequestValidator() =>
        RuleFor(x => x.Revision).MaximumLength(SourceRepositoryValidation.RevisionMaxLength).WithMessage(SourceRepositoryValidation.RevisionMessage);
}

public sealed class TestSourceConnectionRequestValidator : AbstractValidator<TestSourceConnectionRequest>
{
    public TestSourceConnectionRequestValidator()
    {
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.CredentialId);
        RuleFor(x => x.Revision).MaximumLength(SourceRepositoryValidation.RevisionMaxLength).WithMessage(SourceRepositoryValidation.RevisionMessage);
    }
}
