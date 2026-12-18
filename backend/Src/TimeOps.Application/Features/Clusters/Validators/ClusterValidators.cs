using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Contracts.Clusters;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Clusters.Validators;

public sealed class CreateClusterFromServerRequestValidator : AbstractValidator<CreateClusterFromServerRequest>
{
    public CreateClusterFromServerRequestValidator()
    {
        RuleFor(x => x.ServerId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Cluster.NameMaxLength).SafeName();
    }
}

internal static class KubeconfigValidation
{
    private const string ApiServerMessage = "Enter an http(s) URL, e.g. https://203.0.113.10:6443.";

    public static void Rules<T>(AbstractValidator<T> v, Func<T, string> kubeconfig, Func<T, string?> context, Func<T, string?> apiServer)
    {
        v.RuleFor(x => kubeconfig(x)).NotEmpty().OverridePropertyName("Kubeconfig");
        v.RuleFor(x => (string?)kubeconfig(x)).MaxUtf8Bytes(Cluster.KubeconfigMaxBytes).OverridePropertyName("Kubeconfig");
        v.RuleFor(x => context(x)).MaximumLength(Cluster.ContextNameMaxLength).OverridePropertyName("Context");
        v.RuleFor(x => apiServer(x)).MaximumLength(Cluster.ApiServerMaxLength)
            .Must(url => string.IsNullOrWhiteSpace(url)
                         || (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)))
            .WithMessage(ApiServerMessage).OverridePropertyName("ApiServer");
    }
}

public sealed class ImportClusterRequestValidator : AbstractValidator<ImportClusterRequest>
{
    public ImportClusterRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Cluster.NameMaxLength).SafeName();
        KubeconfigValidation.Rules(this, x => x.Kubeconfig, x => x.Context, x => x.ApiServer);
    }
}

public sealed class ReplaceKubeconfigRequestValidator : AbstractValidator<ReplaceKubeconfigRequest>
{
    public ReplaceKubeconfigRequestValidator() => KubeconfigValidation.Rules(this, x => x.Kubeconfig, x => x.Context, x => x.ApiServer);
}
