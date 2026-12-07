using FluentValidation;
using TimeOps.Contracts.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.DomainNames.Validators;

/// <summary>Shape only; the name's format is the <see cref="Hostname"/> value object's (BASE_DOMAIN_INVALID).</summary>
public sealed class CreateBaseDomainRequestValidator : AbstractValidator<CreateBaseDomainRequest>
{
    /// <summary>
    /// Shape bound only: any hostname with a leading <c>*.</c>. Names over <see cref="BaseDomain.NameMaxLength"/> are
    /// refused by the service with the reason (BASE_DOMAIN_INVALID).
    /// </summary>
    public const int NameInputMaxLength = Hostname.MaxLength + 2;

    public CreateBaseDomainRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(NameInputMaxLength);
        RuleFor(x => x.DockerHostId).NotEmpty();
    }
}
