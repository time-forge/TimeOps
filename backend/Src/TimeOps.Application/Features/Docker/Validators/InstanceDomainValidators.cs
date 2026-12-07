using FluentValidation;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker.Validators;

/// <summary>Shape only; the hostname's format is the <see cref="Hostname"/> value object's (DOMAIN_INVALID).</summary>
public sealed class SetInstanceDomainRequestValidator : AbstractValidator<SetInstanceDomainRequest>
{
    private const string HstsMessage = "HSTS needs HTTPS.";

    public SetInstanceDomainRequestValidator()
    {
        RuleFor(x => x.TargetKind).IsInEnum();
        RuleFor(x => x.TargetId).NotEmpty();
        RuleFor(x => x.Hostname).NotEmpty().MaximumLength(Hostname.MaxLength * 2);
        RuleFor(x => x.Hsts).Must(h => h != true).When(x => x.Https == false).WithMessage(HstsMessage);
    }
}
