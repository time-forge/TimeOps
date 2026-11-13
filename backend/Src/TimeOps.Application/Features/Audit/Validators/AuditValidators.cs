using FluentValidation;
using TimeOps.Contracts.Audit;

namespace TimeOps.Application.Features.Audit.Validators;

public sealed class AuditEventListRequestValidator : AbstractValidator<AuditEventListRequest>
{
    public const int MaxRangeDays = 90;
    public const int DefaultRangeDays = 7;
    public const int MaxPageSize = 200;
    public const int DefaultPageSize = 50;
    public const int SearchMaxLength = 200;

    public AuditEventListRequestValidator()
    {
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(SearchMaxLength);
        RuleFor(x => x.Category).Must(c => c is null || AuditMappings.ParseCategory(c) is not null).WithMessage("Unknown category.");
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.From < x.To)
            .WithMessage("'from' must be before 'to'.").OverridePropertyName(nameof(AuditEventListRequest.From));
        RuleFor(x => x).Must(x => x.From is null || x.To is null || (x.To.Value - x.From.Value).TotalDays <= MaxRangeDays)
            .WithMessage($"Pick a range of at most {MaxRangeDays} days.").OverridePropertyName(nameof(AuditEventListRequest.From));
        RuleFor(x => x.ClusterId).Must(id => id != Guid.Empty);
    }
}
