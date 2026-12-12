using System.Text.RegularExpressions;
using FluentValidation;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using BuildMethod = TimeOps.Contracts.Builds.BuildMethod;
using BuildSourceKind = TimeOps.Contracts.Builds.BuildSourceKind;

namespace TimeOps.Application.Features.Builds.Validators;

/// <summary>
/// Shape checks of a build request. The engine validates the same values again before anything reaches a host
/// (<c>TimeOps.Builds</c>); these give the form field-level messages first. Patterns end with <c>\z</c>, never <c>$</c>.
/// </summary>
public sealed partial class StartBuildRequestValidator : AbstractValidator<StartBuildRequest>
{
    private const string RelativePathMessage = "Use a path relative to the source, without '..', a leading '/' or a backslash.";
    private const string ImageNameMessage = "Use a lower-case image name: letters, digits, '.', '_', '-', '/' (e.g. shop/web), optionally with a registry host.";
    private const string ImageTagMessage = "Use letters, digits, '_', '.', '-' (not starting with '.' or '-'), at most 128 characters.";
    private const string RevisionMessage = "Use a branch, tag or commit SHA without spaces.";
    private const string AbsolutePathMessage = "Use an absolute directory path.";
    private const string RepositoryOnlyMessage = "Only repository builds take a repository and a revision.";
    private const string PathOnlyMessage = "Only path builds take a directory.";
    private const char PathSeparator = '/';
    private const string ParentSegment = "..";

    [GeneratedRegex(@"^(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*(?::[0-9]{1,5})?/)?[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)*\z")]
    private static partial Regex ImageName();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z")]
    private static partial Regex ImageTag();

    [GeneratedRegex(@"^[^\s~^:?*\[\\]+\z")]
    private static partial Regex Revision();

    public StartBuildRequestValidator()
    {
        RuleFor(x => x.SourceKind).IsInEnum();
        RuleFor(x => x.DockerHostId).NotEmpty();
        RuleFor(x => x.BuildMethod).IsInEnum().When(x => x.BuildMethod is not null);

        When(x => x.SourceKind == BuildSourceKind.Repository, () =>
        {
            RuleFor(x => x.RepositoryId).NotEmpty();
            RuleFor(x => x.Revision).MaximumLength(BuildRun.RevisionMaxLength).Matches(Revision()).WithMessage(RevisionMessage)
                .When(x => !string.IsNullOrEmpty(x.Revision));
            RuleFor(x => x.SourcePath).Null().WithMessage(PathOnlyMessage);
        });
        When(x => x.SourceKind == BuildSourceKind.Path, () =>
        {
            RuleFor(x => x.SourcePath).NotEmpty().MaximumLength(BuildRun.PathMaxLength)
                .Must(p => p is not null && Path.IsPathFullyQualified(p)).WithMessage(AbsolutePathMessage);
            RuleFor(x => x.RepositoryId).Null().WithMessage(RepositoryOnlyMessage);
            RuleFor(x => x.Revision).Null().WithMessage(RepositoryOnlyMessage);
        });

        RuleFor(x => x.DockerfilePath).MaximumLength(BuildRun.RelativePathMaxLength).Must(IsRelative).WithMessage(RelativePathMessage)
            .When(x => x.DockerfilePath is not null);
        RuleFor(x => x.ContextPath).MaximumLength(BuildRun.RelativePathMaxLength)
            .Must(p => p == BuildRun.RootContext || IsRelative(p)).WithMessage(RelativePathMessage)
            .When(x => x.ContextPath is not null);
        RuleFor(x => x.ImageName).MaximumLength(BuildRun.ImageNameMaxLength).Matches(ImageName()).WithMessage(ImageNameMessage)
            .When(x => !string.IsNullOrEmpty(x.ImageName));
        RuleFor(x => x.ImageTag).Matches(ImageTag()).WithMessage(ImageTagMessage).When(x => !string.IsNullOrEmpty(x.ImageTag));
        RuleFor(x => x.TimeoutSeconds).InclusiveBetween(BuildRun.MinTimeoutSeconds, BuildRun.MaxTimeoutSeconds).When(x => x.TimeoutSeconds is not null);
    }

    /// <summary>Relative, no empty / <c>.</c> / <c>..</c> segment, no backslash, no line break.</summary>
    internal static bool IsRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(PathSeparator) || path.Contains('\\') || path.Contains('\n') || path.Contains('\r'))
            return false;
        return path.Split(PathSeparator).All(s => s.Length > 0 && s != ParentSegment && s != BuildRun.RootContext);
    }
}

public sealed class BuildRunListRequestValidator : AbstractValidator<BuildRunListRequest>
{
    private static readonly string InvalidStatusMessage =
        $"Status must be one of: {string.Join(", ", Enum.GetNames<TimeOps.Contracts.Runs.RunStatus>().Select(n => n.ToLowerInvariant()))}.";

    public BuildRunListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Status).Must((r, _) => r.ParsedStatus is not null).When(x => !string.IsNullOrEmpty(x.Status)).WithMessage(InvalidStatusMessage);
    }
}
