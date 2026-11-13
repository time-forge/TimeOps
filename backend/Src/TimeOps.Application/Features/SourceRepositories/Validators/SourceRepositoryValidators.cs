using FluentValidation;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using AuthType = TimeOps.Contracts.SourceRepositories.SourceAuthType;

namespace TimeOps.Application.Features.SourceRepositories.Validators;

internal static class SourceRepositoryValidation
{
    public const string NameMessage =
        "Use lowercase letters, digits and '-', starting and ending with a letter or digit (at most 63 characters), e.g. platform-charts.";
    public const string UrlMessage = "Enter the repository's HTTPS URL, e.g. https://github.com/org/repo.git.";
    public const string RevisionMessage = "Enter a branch, tag or full commit SHA.";
    public const int RevisionMaxLength = 255;

    public static void Connection<T>(AbstractValidator<T> v, Func<T, string> url, Func<T, AuthType> authType, Func<T, string?> username,
        Func<T, string?> token)
    {
        v.RuleFor(x => url(x)).NotEmpty().WithMessage(UrlMessage).MaximumLength(SourceRepository.UrlMaxLength)
            .OverridePropertyName(nameof(CreateSourceRepositoryRequest.Url));
        v.RuleFor(x => authType(x)).IsInEnum().OverridePropertyName(nameof(CreateSourceRepositoryRequest.AuthType));
        v.RuleFor(x => username(x)).MaximumLength(SourceRepository.UsernameMaxLength)
            .OverridePropertyName(nameof(CreateSourceRepositoryRequest.Username));
        v.RuleFor(x => token(x)).MaximumLength(SourceRepository.TokenMaxLength)
            .Must(t => t is null || !t.Any(char.IsWhiteSpace)).WithMessage("The token must not contain spaces or line breaks.")
            .OverridePropertyName(nameof(CreateSourceRepositoryRequest.Token));
    }
}

public sealed class CreateSourceRepositoryRequestValidator : AbstractValidator<CreateSourceRepositoryRequest>
{
    public CreateSourceRepositoryRequestValidator()
    {
        RuleFor(x => x.Name).Must(SourceRepository.IsValidName).WithMessage(SourceRepositoryValidation.NameMessage);
        RuleFor(x => x.Description).MaximumLength(SourceRepository.DescriptionMaxLength);
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.AuthType, x => x.Username, x => x.Token);
    }
}

public sealed class UpdateSourceRepositoryRequestValidator : AbstractValidator<UpdateSourceRepositoryRequest>
{
    public UpdateSourceRepositoryRequestValidator()
    {
        RuleFor(x => x.Description).MaximumLength(SourceRepository.DescriptionMaxLength);
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.AuthType, x => x.Username, x => x.Token);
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
        SourceRepositoryValidation.Connection(this, x => x.Url, x => x.AuthType, x => x.Username, x => x.Token);
        RuleFor(x => x.Revision).MaximumLength(SourceRepositoryValidation.RevisionMaxLength).WithMessage(SourceRepositoryValidation.RevisionMessage);
    }
}
