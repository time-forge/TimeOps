using System.Text.RegularExpressions;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Rendering;
using TimeOps.Application.Features.Variables;
using TimeOps.Kubernetes.Secrets;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;

namespace TimeOps.Application.Features.Apps.Validators;

internal static partial class AppValidation
{
    public const string HttpsScheme = "https://";
    public const string HttpScheme = "http://";
    public const string OciScheme = "oci://";
    private const string Latest = "latest";
    private const string DnsLabelMessage = "Use lowercase letters, digits and '-', starting and ending with a letter or digit.";
    private const string RepoUrlMessage = "Use an https:// (or http://) Helm repository URL.";
    private const string OciUrlMessage = "Use an oci:// chart reference.";
    private const string ChartMessage = "Use the chart's name in the repository (e.g. redis): letters, digits, '.', '_' and '-'.";
    private const string VersionMessage = "Pin a chart version (\"latest\" is not allowed).";
    private const string NoManifestsMessage = "The YAML holds no Kubernetes objects.";

    private const string DnsSubdomainMessage = "Use a Kubernetes object name: lowercase letters, digits, '-' and '.'.";
    private const string CanonicalKeyMessage = "Use the canonical secret name (UPPER_SNAKE_CASE, e.g. DB_PASSWORD).";
    private static readonly string TooManyNamesMessage =
        $"Too many secret references: at most {App.MaxSecretNames} names and {App.SecretNamesJsonMaxLength} characters of names in all.";

    [GeneratedRegex("^[a-z0-9]([-a-z0-9]*[a-z0-9])?\\z")]
    private static partial Regex DnsLabel();

    [GeneratedRegex("^[a-z0-9]([-a-z0-9]*[a-z0-9])?(\\.[a-z0-9]([-a-z0-9]*[a-z0-9])?)*\\z")]
    private static partial Regex DnsSubdomain();

    /// <summary>"auth.password: '${{ DB }}' is not a secret reference…" (path, then why).</summary>
    private static string Describe(PlaceholderIssue issue) => $"{issue.Path}: {issue.Message}";

    /// <summary>The managed Secret: an optional object name and canonical secret names.</summary>
    public static void ManagedSecret<T>(AbstractValidator<T> v, Func<T, string?> name, Func<T, IReadOnlyList<string>?> keys)
    {
        v.RuleFor(x => name(x)).MaximumLength(App.ManagedSecretNameMaxLength)
            .Must(n => n is null || DnsSubdomain().IsMatch(n)).WithMessage(DnsSubdomainMessage).OverridePropertyName("ManagedSecretName");
        v.RuleFor(x => keys(x)).Must(k => k is null || App.FitsSecretNames(k)).WithMessage(TooManyNamesMessage)
            .OverridePropertyName("ManagedSecretKeys");
        v.RuleForEach(x => keys(x) ?? Array.Empty<string>()).Must(k => k is not null && SecretNames.Pattern().IsMatch(k))
            .WithMessage(CanonicalKeyMessage).OverridePropertyName("ManagedSecretKeys");
    }

    /// <summary>Optional ordered group ids: 1 to <see cref="App.MaxVariableGroups"/>, no empty id, no repeat.</summary>
    public static void VariableGroups<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<Guid>?> groupIds)
    {
        v.RuleFor(x => groupIds(x))
            .Must(ids => ids is null || ids.Count is > 0 and <= App.MaxVariableGroups)
            .WithMessage($"Attach between 1 and {App.MaxVariableGroups} variable groups.")
            .Must(ids => ids is null || (ids.All(id => id != Guid.Empty) && ids.Distinct().Count() == ids.Count))
            .WithMessage("Attach each variable group once.")
            .OverridePropertyName(nameof(CreateAppRequest.VariableGroupIds));
    }

    private static readonly string TooManyVariablesMessage =
        $"Too many variable references: at most {App.MaxSecretNames} names and {App.SecretNamesJsonMaxLength} characters of names in all.";

    /// <summary>All names the source and the managed Secret reference, and the variables it references, must fit the application's columns.</summary>
    public static void SecretReferences<T>(AbstractValidator<T> v, Func<T, AppSourceType> type, Func<T, string?> yaml, Func<T, string?> values,
        Func<T, IReadOnlyList<string>?> keys)
    {
        v.RuleFor(x => x).Custom((request, context) =>
        {
            IReadOnlyList<string> names, variables;
            try
            {
                names = AppSecretReferences.Collect(type(request).ToDomain(), yaml(request), values(request), keys(request) ?? []);
                variables = VariableReferences.Collect(type(request).ToDomain(), yaml(request), values(request));
            }
            catch (Exception error) when (error is ManifestFormatException or YamlDotNet.Core.YamlException)
            {
                return; // the source rules report it
            }
            var property = type(request) == AppSourceType.Yaml ? "Yaml" : "ValuesYaml";
            if (!App.FitsSecretNames(names)) context.AddFailure(new FluentValidation.Results.ValidationFailure(property, TooManyNamesMessage));
            if (!App.FitsSecretNames(variables)) context.AddFailure(new FluentValidation.Results.ValidationFailure(property, TooManyVariablesMessage));
        });
    }

    /// <summary>Git source: required for type Git (repository, engine path / revision rules, value files), refused otherwise.</summary>
    public static void Git<T>(AbstractValidator<T> v, Func<T, AppSourceType> type, Func<T, AppGitSourceRequest?> git)
    {
        v.When(x => type(x) == AppSourceType.Git, () =>
        {
            v.RuleFor(x => git(x)).NotNull().WithMessage(GitRequiredMessage).OverridePropertyName(GitProperty);
            v.RuleFor(x => git(x)!.RepositoryId).NotEmpty().WithMessage(GitRepositoryMessage).When(x => git(x) is not null)
                .OverridePropertyName(GitRepositoryProperty);
            v.RuleFor(x => git(x)!.Path).MaximumLength(App.SourcePathMaxLength)
                .Must(p => string.IsNullOrWhiteSpace(p) || TimeOps.Sources.SourceRules.IsValidPath(p.Trim().TrimEnd('/')))
                .WithMessage(GitPathMessage).When(x => git(x) is not null).OverridePropertyName(GitPathProperty);
            v.RuleFor(x => git(x)!.Revision).MaximumLength(App.SourceRevisionMaxLength)
                .Must(r => string.IsNullOrWhiteSpace(r) || TimeOps.Sources.SourceRules.IsValidRevision(r.Trim()))
                .WithMessage(GitRevisionMessage).When(x => git(x) is not null).OverridePropertyName(GitRevisionProperty);
            v.RuleFor(x => git(x)!.ValueFiles)
                .Must(f => f is null || f.Count(n => !string.IsNullOrWhiteSpace(n)) <= App.MaxValueFiles)
                .WithMessage(TooManyValueFilesMessage)
                .Must(f => f is null || f.Where(n => !string.IsNullOrWhiteSpace(n)).All(n => n.Trim().Length <= App.SourcePathMaxLength
                    && TimeOps.Sources.SourceRules.IsValidPath(n.Trim())))
                .WithMessage(GitValueFileMessage).When(x => git(x) is not null).OverridePropertyName(GitValueFilesProperty);
        });
        v.When(x => type(x) != AppSourceType.Git, () =>
            v.RuleFor(x => git(x)).Null().WithMessage(GitOnlyMessage).OverridePropertyName(GitProperty));
    }

    private const string GitProperty = nameof(CreateAppRequest.Git);
    private const string GitRepositoryProperty = GitProperty + "." + nameof(AppGitSourceRequest.RepositoryId);
    private const string GitPathProperty = GitProperty + "." + nameof(AppGitSourceRequest.Path);
    private const string GitRevisionProperty = GitProperty + "." + nameof(AppGitSourceRequest.Revision);
    private const string GitValueFilesProperty = GitProperty + "." + nameof(AppGitSourceRequest.ValueFiles);
    private static readonly string TooManyValueFilesMessage = $"At most {App.MaxValueFiles} value files.";
    private const string GitRequiredMessage = "Choose a repository, a path and a revision.";
    private const string GitRepositoryMessage = "Choose a repository.";
    private const string GitPathMessage = "Use a relative path in the repository (e.g. apps/n8n), without '.' or '..'.";
    private const string GitRevisionMessage = "Use a branch, a tag, refs/... or a full commit SHA.";
    private const string GitValueFileMessage = "Use paths relative to the chart's directory (e.g. values-prod.yaml), without '..'.";
    private const string GitOnlyMessage = "A Git source is only allowed with the source type Git.";

    public static IRuleBuilderOptions<T, string> DnsLabelRule<T>(this IRuleBuilder<T, string> rule, int max) =>
        rule.NotEmpty().MaximumLength(max).Must(v => v is null || DnsLabel().IsMatch(v)).WithMessage(DnsLabelMessage);

    /// <summary>Source and values rules shared by create and update.</summary>
    public static void Source<T>(AbstractValidator<T> v, Func<T, AppSourceType> type, Func<T, string?> repoUrl, Func<T, string?> chart,
        Func<T, string?> version, Func<T, string?> yaml, Func<T, string?> values, Func<T, int?> timeout)
    {
        v.RuleFor(x => type(x)).IsInEnum().OverridePropertyName("SourceType");
        v.When(x => type(x) == AppSourceType.HelmRepo, () =>
        {
            v.RuleFor(x => repoUrl(x)).NotEmpty().MaximumLength(App.RepoUrlMaxLength)
                .Must(u => u is null || u.StartsWith(HttpsScheme, StringComparison.Ordinal) || u.StartsWith(HttpScheme, StringComparison.Ordinal))
                .WithMessage(RepoUrlMessage).OverridePropertyName("RepoUrl");
            v.RuleFor(x => chart(x)).NotEmpty().MaximumLength(App.ChartMaxLength)
                .Must(c => string.IsNullOrWhiteSpace(c) || ChartRules.IsValidName(c.Trim())).WithMessage(ChartMessage)
                .OverridePropertyName("Chart");
        });
        v.When(x => type(x) == AppSourceType.Oci, () =>
        {
            v.RuleFor(x => repoUrl(x)).NotEmpty().MaximumLength(App.RepoUrlMaxLength)
                .Must(u => u is null || u.StartsWith(OciScheme, StringComparison.Ordinal)).WithMessage(OciUrlMessage)
                .OverridePropertyName("RepoUrl");
            v.RuleFor(x => chart(x)).MaximumLength(App.ChartMaxLength).OverridePropertyName("Chart");
        });
        v.When(x => type(x) is AppSourceType.HelmRepo or AppSourceType.Oci, () =>
            v.RuleFor(x => version(x)).NotEmpty().MaximumLength(App.VersionMaxLength)
                .Must(s => !string.Equals(s?.Trim(), Latest, StringComparison.OrdinalIgnoreCase)).WithMessage(VersionMessage)
                .OverridePropertyName("Version"));
        v.When(x => type(x) == AppSourceType.Yaml, () =>
            v.RuleFor(x => yaml(x)).NotEmpty().MaxUtf8Bytes(App.YamlMaxBytes).OverridePropertyName("Yaml")
                .Custom((text, context) =>
                {
                    if (string.IsNullOrWhiteSpace(text) || !Utf8Limit.Fits(text, App.YamlMaxBytes)) return;
                    try
                    {
                        var manifests = ManifestParser.Parse(text);
                        if (manifests.Count == 0) context.AddFailure(NoManifestsMessage);
                        foreach (var issue in SecretPlaceholders.ScanManifests(manifests).Issues) context.AddFailure(Describe(issue));
                    }
                    catch (ManifestFormatException error)
                    {
                        context.AddFailure(error.Message);
                    }
                }));
        v.RuleFor(x => values(x)).MaxUtf8Bytes(App.ValuesMaxBytes).OverridePropertyName("ValuesYaml")
            .Custom((text, context) =>
            {
                if (text is null || !Utf8Limit.Fits(text, App.ValuesMaxBytes)) return;
                if (HelmValues.Validate(text) is { } error)
                {
                    context.AddFailure(error);
                    return;
                }
                foreach (var issue in SecretPlaceholders.ScanValues(text).Issues) context.AddFailure(Describe(issue));
            });
        v.RuleFor(x => timeout(x)).InclusiveBetween(App.MinTimeoutSeconds, App.MaxTimeoutSeconds).OverridePropertyName("TimeoutSeconds");
    }
}

public sealed class CreateAppRequestValidator : AbstractValidator<CreateAppRequest>
{
    public CreateAppRequestValidator()
    {
        RuleFor(x => x.ClusterId).NotEmpty();
        RuleFor(x => x.Name).DnsLabelRule(App.NameMaxLength);
        RuleFor(x => x.Namespace).DnsLabelRule(App.NamespaceMaxLength);
        AppValidation.Source(this, x => x.SourceType, x => x.RepoUrl, x => x.Chart, x => x.Version, x => x.Yaml, x => x.ValuesYaml, x => x.TimeoutSeconds);
        AppValidation.ManagedSecret(this, x => x.ManagedSecretName, x => x.ManagedSecretKeys);
        AppValidation.SecretReferences(this, x => x.SourceType, x => x.Yaml, x => x.ValuesYaml, x => x.ManagedSecretKeys);
        AppValidation.VariableGroups(this, x => x.VariableGroupIds);
        AppValidation.Git(this, x => x.SourceType, x => x.Git);
    }
}

public sealed class UpdateAppRequestValidator : AbstractValidator<UpdateAppRequest>
{
    public UpdateAppRequestValidator()
    {
        AppValidation.Source(this, x => x.SourceType, x => x.RepoUrl, x => x.Chart, x => x.Version, x => x.Yaml, x => x.ValuesYaml, x => x.TimeoutSeconds);
        AppValidation.ManagedSecret(this, x => x.ManagedSecretName, x => x.ManagedSecretKeys);
        AppValidation.SecretReferences(this, x => x.SourceType, x => x.Yaml, x => x.ValuesYaml, x => x.ManagedSecretKeys);
        AppValidation.VariableGroups(this, x => x.VariableGroupIds);
        AppValidation.Git(this, x => x.SourceType, x => x.Git);
    }
}

public sealed class AppListRequestValidator : AbstractValidator<AppListRequest>
{
    public AppListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Paging.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
        RuleFor(x => x.Search).MaximumLength(Paging.SearchMaxLength);
    }
}
