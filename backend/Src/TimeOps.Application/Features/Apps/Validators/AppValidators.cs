using System.Text.RegularExpressions;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Rendering;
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
    private const string VersionMessage = "Pin a chart version (\"latest\" is not allowed).";
    private const string NoManifestsMessage = "The YAML holds no Kubernetes objects.";

    [GeneratedRegex("^[a-z0-9]([-a-z0-9]*[a-z0-9])?$")]
    private static partial Regex DnsLabel();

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
            v.RuleFor(x => chart(x)).NotEmpty().MaximumLength(App.ChartMaxLength).OverridePropertyName("Chart");
        });
        v.When(x => type(x) == AppSourceType.Oci, () =>
        {
            v.RuleFor(x => repoUrl(x)).NotEmpty().MaximumLength(App.RepoUrlMaxLength)
                .Must(u => u is null || u.StartsWith(OciScheme, StringComparison.Ordinal)).WithMessage(OciUrlMessage)
                .OverridePropertyName("RepoUrl");
            v.RuleFor(x => chart(x)).MaximumLength(App.ChartMaxLength).OverridePropertyName("Chart");
        });
        v.When(x => type(x) != AppSourceType.Yaml, () =>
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
                        if (ManifestParser.Parse(text).Count == 0) context.AddFailure(NoManifestsMessage);
                    }
                    catch (ManifestFormatException error)
                    {
                        context.AddFailure(error.Message);
                    }
                }));
        v.RuleFor(x => values(x)).MaxUtf8Bytes(App.ValuesMaxBytes).OverridePropertyName("ValuesYaml")
            .Custom((text, context) =>
            {
                if (text is not null && Utf8Limit.Fits(text, App.ValuesMaxBytes) && HelmValues.Validate(text) is { } error) context.AddFailure(error);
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
    }
}

public sealed class UpdateAppRequestValidator : AbstractValidator<UpdateAppRequest>
{
    public UpdateAppRequestValidator() =>
        AppValidation.Source(this, x => x.SourceType, x => x.RepoUrl, x => x.Chart, x => x.Version, x => x.Yaml, x => x.ValuesYaml, x => x.TimeoutSeconds);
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
