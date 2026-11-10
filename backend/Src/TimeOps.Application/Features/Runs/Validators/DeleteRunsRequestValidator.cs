using FluentValidation;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Runs.Validators;

public sealed class DeleteRunsRequestValidator : AbstractValidator<DeleteRunsRequest>
{
    public DeleteRunsRequestValidator()
    {
        RuleFor(x => x.Ids).NotNull().NotEmpty();
        RuleFor(x => x.Ids.Count).LessThanOrEqualTo(DeleteRunsRequest.MaxIds).OverridePropertyName(nameof(DeleteRunsRequest.Ids))
            .When(x => x.Ids is not null);
    }
}
