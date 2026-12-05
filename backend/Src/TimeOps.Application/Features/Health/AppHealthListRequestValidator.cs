using FluentValidation;
using TimeOps.Contracts.Health;

namespace TimeOps.Application.Features.Health;

public sealed class AppHealthListRequestValidator : AbstractValidator<AppHealthListRequest>
{
    private const string KindMessage = "Use cluster_application or docker_application.";
    private static readonly string TooManyMessage = $"At most {AppHealthListRequest.MaxAppIds} application ids.";

    public AppHealthListRequestValidator()
    {
        RuleFor(x => x.Kind).Must((r, _) => r.ParsedKind is not null).When(x => !string.IsNullOrEmpty(x.Kind)).WithMessage(KindMessage);
        RuleFor(x => x.AppIds).Must(ids => ids is null || ids.Count <= AppHealthListRequest.MaxAppIds).WithMessage(TooManyMessage);
    }
}
