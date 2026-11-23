namespace TimeOps.Application.Features.Charts;

/// <summary>
/// Repositories offered before the workspace uses any: maintained by their projects (no frozen Bitnami images).
/// </summary>
public static class ChartSuggestions
{
    public sealed record Suggestion(string Name, string Url);

    public static readonly IReadOnlyList<Suggestion> All =
    [
        new("cloudnative-pg", "https://cloudnative-pg.github.io/charts"),
        new("percona", "https://percona.github.io/percona-helm-charts"),
        new("jetstack", "https://charts.jetstack.io"),
        new("ingress-nginx", "https://kubernetes.github.io/ingress-nginx"),
        new("prometheus-community", "https://prometheus-community.github.io/helm-charts"),
        new("grafana", "https://grafana.github.io/helm-charts"),
        new("argo", "https://argoproj.github.io/argo-helm"),
        new("longhorn", "https://charts.longhorn.io"),
        new("cloudflare", "https://cloudflare.github.io/helm-charts"),
    ];
}
