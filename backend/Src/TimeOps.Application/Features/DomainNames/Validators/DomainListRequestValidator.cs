using FluentValidation;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;

namespace TimeOps.Application.Features.DomainNames.Validators;

public sealed class DomainListRequestValidator : AbstractValidator<DomainListRequest>
{
    private static readonly string InvalidCertStatusMessage =
        $"Certificate status must be one of: {string.Join(", ", Enum.GetNames<DomainCertStatus>().Select(ToSnakeCase))}.";

    public DomainListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(Paging.SearchMaxLength);
        RuleFor(x => x.CertStatus).Must((r, _) => r.ParsedCertStatus is not null).When(x => !string.IsNullOrEmpty(x.CertStatus))
            .WithMessage(InvalidCertStatusMessage);
        RuleFor(x => x.ExpiringWithinDays).InclusiveBetween(0, DomainListRequest.MaxExpiringWithinDays);
    }

    private static string ToSnakeCase(string name) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
}
