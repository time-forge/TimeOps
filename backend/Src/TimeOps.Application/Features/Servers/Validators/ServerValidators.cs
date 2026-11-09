using FluentValidation;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Servers.Validators;

internal static class ServerValidation
{
    public static void Connection<T>(AbstractValidator<T> v, Func<T, string> host, Func<T, int> port, Func<T, string> username)
    {
        v.RuleFor(x => host(x)).NotEmpty().MaximumLength(Server.HostMaxLength).OverridePropertyName("Host");
        v.RuleFor(x => port(x)).InclusiveBetween(Server.MinPort, Server.MaxPort).OverridePropertyName("Port");
        v.RuleFor(x => username(x)).NotEmpty().MaximumLength(Server.UsernameMaxLength).OverridePropertyName("Username");
    }
}

public sealed class PasswordAuthValidator : AbstractValidator<PasswordServerAuth>
{
    public PasswordAuthValidator() =>
        RuleFor(x => x.Password).NotEmpty().MaximumLength(Credential.PasswordMaxLength);
}

public sealed class SshKeyAuthValidator : AbstractValidator<SshKeyServerAuth>
{
    public SshKeyAuthValidator()
    {
        RuleFor(x => x.PrivateKey).NotEmpty().MaximumLength(Credential.PrivateKeyMaxLength);
        RuleFor(x => x.Passphrase).MaximumLength(Credential.PassphraseMaxLength);
    }
}

public sealed class CreateServerRequestValidator : AbstractValidator<CreateServerRequest>
{
    public CreateServerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Server.NameMaxLength);
        ServerValidation.Connection(this, x => x.Host, x => x.Port, x => x.Username);
        RuleFor(x => x.Auth).NotNull();
        RuleFor(x => x.Auth).SetInheritanceValidator(v =>
        {
            v.Add(new PasswordAuthValidator());
            v.Add(new SshKeyAuthValidator());
        });
        RuleFor(x => x.CredentialName).MaximumLength(Credential.NameMaxLength);
        RuleFor(x => x.TrustedHostKeyFingerprint).NotEmpty().MaximumLength(Server.HostKeyFingerprintMaxLength);
    }
}

public sealed class UpdateServerRequestValidator : AbstractValidator<UpdateServerRequest>
{
    public UpdateServerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Server.NameMaxLength);
        ServerValidation.Connection(this, x => x.Host, x => x.Port, x => x.Username);
        RuleFor(x => x.Auth).SetInheritanceValidator(v =>
        {
            v.Add(new PasswordAuthValidator());
            v.Add(new SshKeyAuthValidator());
        });
        RuleFor(x => x.TrustedHostKeyFingerprint).NotEmpty().MaximumLength(Server.HostKeyFingerprintMaxLength);
    }
}

public sealed class TestConnectionRequestValidator : AbstractValidator<TestConnectionRequest>
{
    public const string AuthOrServerMessage = "Enter a password or SSH key, or test an existing server.";

    public TestConnectionRequestValidator()
    {
        ServerValidation.Connection(this, x => x.Host, x => x.Port, x => x.Username);
        RuleFor(x => x.Auth).NotNull().When(x => x.ServerId is null).WithMessage(AuthOrServerMessage);
        RuleFor(x => x.Auth).SetInheritanceValidator(v =>
        {
            v.Add(new PasswordAuthValidator());
            v.Add(new SshKeyAuthValidator());
        });
    }
}
