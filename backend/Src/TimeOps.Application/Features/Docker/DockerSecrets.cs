using TimeOps.Docker;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// <c>${{ secrets.NAME }}</c> in a Docker application's compose file (spec 2026-12-04-docker-secrets-design): references in
/// any string value (the Helm values rules, <see cref="SecretPlaceholders"/>). On the host each reference becomes the
/// compose variable <c>${TIMEOPS_SECRET_NAME}</c> and the values go to the env file, so a value never passes through YAML.
/// Workspace variables (<c>${{ vars.NAME }}</c>) go the same way, as <c>${TIMEOPS_VAR_NAME}</c>.
/// </summary>
public static class DockerSecrets
{
    private const string VariableOpen = "${";
    private const string VariableClose = "}";

    /// <summary>The names the compose file references (validated sources: issues were refused on save).</summary>
    public static IReadOnlyList<string> Collect(string compose) => [.. SecretPlaceholders.ScanValues(compose).Names];

    /// <summary>The workspace variable names the compose file references.</summary>
    public static IReadOnlyList<string> CollectVariables(string compose) => [.. SecretPlaceholders.ScanValues(compose).Variables];

    /// <summary>
    /// The compose file for the host: each reference replaced by its variable, every other <c>${{</c> (an escape, a
    /// malformed reference) written <c>$${{</c>, which compose reads as a literal <c>${{</c>. Unchanged when it holds no
    /// <c>${{</c>.
    /// </summary>
    public static string HostCompose(string compose, IReadOnlyCollection<string> names, IReadOnlyCollection<string>? variables = null) =>
        compose.Contains(SecretPlaceholders.Open, StringComparison.Ordinal)
            ? SecretPlaceholders.SubstituteValues(compose,
                names.ToDictionary(n => n, n => VariableOpen + ComposeEnvFile.Variable(n) + VariableClose, StringComparer.Ordinal), keepEscaped: true,
                (variables ?? []).ToDictionary(n => n, n => VariableOpen + ComposeEnvFile.WorkspaceVariable(n) + VariableClose, StringComparer.Ordinal))
            : compose;

    /// <summary>
    /// The env file with the resolved secret values, a template's stored secret inputs and the resolved variable values; null
    /// when the run uses none (the host's file is then removed).
    /// </summary>
    /// <exception cref="ArgumentException">A value holds a carriage return (<see cref="ComposeEnvFile.CanHold"/>).</exception>
    public static string? EnvFile(IReadOnlyDictionary<string, string> secrets, IReadOnlyDictionary<string, string> inputs,
        IReadOnlyDictionary<string, string>? variables = null) =>
        secrets.Count + inputs.Count + (variables?.Count ?? 0) == 0
            ? null
            : ComposeEnvFile.Format(secrets.Select(v => KeyValuePair.Create(ComposeEnvFile.Variable(v.Key), v.Value))
                .Concat(inputs.Select(v => KeyValuePair.Create(ComposeEnvFile.InputVariable(v.Key), v.Value)))
                .Concat((variables ?? new Dictionary<string, string>()).Select(v => KeyValuePair.Create(ComposeEnvFile.WorkspaceVariable(v.Key), v.Value)))
                .ToDictionary(StringComparer.Ordinal));
}
