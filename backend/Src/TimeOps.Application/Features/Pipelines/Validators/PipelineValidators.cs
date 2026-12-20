using System.Text.RegularExpressions;
using FluentValidation;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Pipelines.Validators;

public sealed class CreatePipelineRequestValidator : AbstractValidator<CreatePipelineRequest>
{
    public CreatePipelineRequestValidator() => RuleFor(x => x.Yaml).NotEmpty().MaximumLength(Pipeline.YamlMaxLength);
}

public sealed class UpdatePipelineRequestValidator : AbstractValidator<UpdatePipelineRequest>
{
    public UpdatePipelineRequestValidator() => RuleFor(x => x.Yaml).NotEmpty().MaximumLength(Pipeline.YamlMaxLength);
}

public sealed partial class StartPipelineRunRequestValidator : AbstractValidator<StartPipelineRunRequest>
{
    private const string CommitMessage = "Use commit SHAs: 7 to 64 characters of 0-9 and a-f.";
    private static readonly string TooManyMessage = $"At most {PipelineParser.MaxSources} commits.";

    [GeneratedRegex(@"^[0-9a-f]{7,64}\z")]
    private static partial Regex Commit();

    public StartPipelineRunRequestValidator() =>
        When(x => x.Commits is not null, () =>
        {
            RuleFor(x => x.Commits).Must(c => c!.Count <= PipelineParser.MaxSources).WithMessage(TooManyMessage);
            RuleFor(x => x.Commits).Must(c => c!.Values.All(sha => sha is not null && Commit().IsMatch(sha))).WithMessage(CommitMessage);
        });
}

public sealed class PipelineRunListRequestValidator : AbstractValidator<PipelineRunListRequest>
{
    public PipelineRunListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
    }
}
