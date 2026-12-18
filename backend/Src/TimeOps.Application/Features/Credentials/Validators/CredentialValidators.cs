using TimeOps.Application.Common;
using FluentValidation;
using TimeOps.Contracts.Credentials;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Credentials.Validators;

internal static class CredentialValidation
{
    public const string NoWhitespaceMessage = "The token must not contain spaces or line breaks.";

    public static void Fields<T>(AbstractValidator<T> v, Func<T, string?> description, Func<T, string?> username, Func<T, string?> password,
        Func<T, string?> token, Func<T, string?> privateKey, Func<T, string?> passphrase)
    {
        v.RuleFor(x => description(x)).MaximumLength(Credential.DescriptionMaxLength).SafeDescription().OverridePropertyName(nameof(CreateCredentialRequest.Description));
        v.RuleFor(x => username(x)).MaximumLength(Credential.UsernameMaxLength).OverridePropertyName(nameof(CreateCredentialRequest.Username));
        v.RuleFor(x => password(x)).MaximumLength(Credential.PasswordMaxLength).OverridePropertyName(nameof(CreateCredentialRequest.Password));
        v.RuleFor(x => token(x)).MaximumLength(Credential.TokenMaxLength).Must(t => t is null || !t.Any(char.IsWhiteSpace))
            .WithMessage(NoWhitespaceMessage).OverridePropertyName(nameof(CreateCredentialRequest.Token));
        v.RuleFor(x => privateKey(x)).MaximumLength(Credential.PrivateKeyMaxLength).OverridePropertyName(nameof(CreateCredentialRequest.PrivateKey));
        v.RuleFor(x => passphrase(x)).MaximumLength(Credential.PassphraseMaxLength).OverridePropertyName(nameof(CreateCredentialRequest.Passphrase));
    }
}

public sealed class CreateCredentialRequestValidator : AbstractValidator<CreateCredentialRequest>
{
    public CreateCredentialRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Credential.NameMaxLength).SafeName();
        RuleFor(x => x.Kind).IsInEnum();
        CredentialValidation.Fields(this, x => x.Description, x => x.Username, x => x.Password, x => x.Token, x => x.PrivateKey, x => x.Passphrase);
        RuleFor(x => x.Username).NotEmpty().When(x => x.Kind == CredentialKind.UsernamePassword);
        RuleFor(x => x.Password).NotEmpty().When(x => x.Kind == CredentialKind.UsernamePassword);
        RuleFor(x => x.Token).NotEmpty().When(x => x.Kind == CredentialKind.Token);
        RuleFor(x => x.PrivateKey).NotEmpty().When(x => x.Kind == CredentialKind.SshKey);
    }
}

public sealed class UpdateCredentialRequestValidator : AbstractValidator<UpdateCredentialRequest>
{
    public UpdateCredentialRequestValidator() =>
        CredentialValidation.Fields(this, x => x.Description, x => x.Username, x => x.Password, x => x.Token, x => x.PrivateKey, x => x.Passphrase);
}
