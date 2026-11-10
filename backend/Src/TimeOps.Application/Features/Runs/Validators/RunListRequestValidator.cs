using FluentValidation;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Runs.Validators;

public sealed class RunListRequestValidator : AbstractValidator<RunListRequest>
{
    private static readonly string InvalidStatusMessage =
        $"Status must be one of: {string.Join(", ", Enum.GetNames<RunStatus>().Select(n => n.ToLowerInvariant()))}.";

    public RunListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(Paging.SearchMaxLength);
        RuleFor(x => x.Status).Must((request, _) => request.ParsedStatus is not null)
            .When(x => !string.IsNullOrEmpty(x.Status))
            .WithMessage(InvalidStatusMessage);
    }
}
