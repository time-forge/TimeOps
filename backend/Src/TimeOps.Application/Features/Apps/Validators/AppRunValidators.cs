using FluentValidation;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Apps.Validators;

public sealed class StartAppRunRequestValidator : AbstractValidator<StartAppRunRequest>
{
    public StartAppRunRequestValidator() => RuleFor(x => x.Mode).IsInEnum();
}

public sealed class AppRunListRequestValidator : AbstractValidator<AppRunListRequest>
{
    private static readonly string InvalidStatusMessage =
        $"Status must be one of: {string.Join(", ", Enum.GetNames<RunStatus>().Select(n => n.ToLowerInvariant()))}.";
    private static readonly string InvalidModeMessage =
        $"Mode must be one of: {string.Join(", ", Enum.GetNames<AppRunMode>().Select(n => n.ToLowerInvariant()))}.";

    public AppRunListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(Paging.SearchMaxLength);
        RuleFor(x => x.Status).Must((r, _) => r.ParsedStatus is not null).When(x => !string.IsNullOrEmpty(x.Status)).WithMessage(InvalidStatusMessage);
        RuleFor(x => x.Mode).Must((r, _) => r.ParsedMode is not null).When(x => !string.IsNullOrEmpty(x.Mode)).WithMessage(InvalidModeMessage);
    }
}
