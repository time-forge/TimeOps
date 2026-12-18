using TimeOps.Kubernetes.Manifests;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Infra.Services.Apps;

public enum GitSourceKind
{
    /// <summary>The path holds a <c>Chart.yaml</c>: rendered with <c>helm template</c>.</summary>
    HelmChart,

    /// <summary>The path holds Kubernetes manifests (<c>*.yaml</c>, <c>*.yml</c>, not recursive).</summary>
    YamlDirectory,
}

/// <summary>What a fetched path holds. Helm: value files as full paths inside the chart. YAML: the files joined in name order.</summary>
public sealed record GitSourceContent(GitSourceKind Kind, IReadOnlyList<string> ValueFiles, string? Yaml);

/// <summary>The fetched path cannot be deployed; the message is for the run log (no secrets in it).</summary>
public sealed class GitSourceException(string message) : Exception(message);

/// <summary>
/// Reads a Git source's path (a snapshot from <c>TimeOps.Sources</c>): Helm chart, plain YAML directory, or a refusal with
/// a clear message (Kustomize, nothing deployable, value files outside the chart, dependencies not vendored).
/// </summary>
public static class GitSourceLayout
{
    public const string ChartFile = "Chart.yaml";
    public const string ChartsDirectory = "charts";
    private const string DependenciesKey = "dependencies";
    private const string YamlSeparator = "\n---\n";
    private static readonly string[] YamlExtensions = [".yaml", ".yml"];
    private static readonly string[] KustomizeFiles = ["kustomization.yaml", "kustomization.yml", "Kustomization"];

    private const string KustomizeMessage = "The path holds a Kustomize overlay ({0}); Kustomize is not supported yet.";
    private const string NothingMessage = "The path has no Chart.yaml and no *.yaml / *.yml manifests.";
    private const string OutsideMessage = "Value file '{0}' is outside the chart's directory.";
    private const string MissingMessage = "Value file '{0}' does not exist in this commit.";
    private const string YamlValueFilesMessage = "Value files apply to Helm charts only; this path holds plain YAML manifests.";
    private const string DependenciesMessage =
        "The chart declares dependencies but charts/ does not hold them: run 'helm dependency build' and commit charts/.";
    private const string UnreadableChartMessage = "Chart.yaml is not valid YAML.";
    private const string UnreadableFileMessage = "'{0}' is not a readable file (a link to a directory?).";

    public static GitSourceContent Read(string root, IReadOnlyList<string> valueFiles)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (KustomizeFiles.FirstOrDefault(f => File.Exists(Path.Combine(fullRoot, f))) is { } kustomize)
            throw new GitSourceException(string.Format(System.Globalization.CultureInfo.InvariantCulture, KustomizeMessage, kustomize));

        if (File.Exists(Path.Combine(fullRoot, ChartFile)))
        {
            CheckDependencies(fullRoot);
            return new GitSourceContent(GitSourceKind.HelmChart, [.. valueFiles.Select(f => ResolveValueFile(fullRoot, f))], null);
        }

        var files = Directory.EnumerateFiles(fullRoot)
            .Where(f => YamlExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0) throw new GitSourceException(NothingMessage);
        if (valueFiles.Count > 0) throw new GitSourceException(YamlValueFilesMessage);
        return new GitSourceContent(GitSourceKind.YamlDirectory, [], string.Join(YamlSeparator, files.Select(ReadManifestFile)));
    }

    /// <summary>A manifest file's text; a name that is not a readable file (e.g. a link to a directory) is the source's fault.</summary>
    private static string ReadManifestFile(string path)
    {
        try
        {
            return File.ReadAllText(path).TrimEnd();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new GitSourceException(string.Format(System.Globalization.CultureInfo.InvariantCulture, UnreadableFileMessage,
                Path.GetFileName(path)));
        }
    }

    private static string ResolveValueFile(string root, string file)
    {
        var full = Path.IsPathRooted(file) ? null : Path.GetFullPath(Path.Combine(root, file));
        if (full is null || !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new GitSourceException(string.Format(System.Globalization.CultureInfo.InvariantCulture, OutsideMessage, file));
        if (!File.Exists(full))
            throw new GitSourceException(string.Format(System.Globalization.CultureInfo.InvariantCulture, MissingMessage, file));
        return full;
    }

    /// <summary><c>helm dependency build</c> would need <c>helm repo add</c> (the host's helm config): dependencies must be vendored.</summary>
    private static void CheckDependencies(string root)
    {
        YamlStream yaml;
        try
        {
            yaml = YamlLimits.Load(File.ReadAllText(Path.Combine(root, ChartFile)));
        }
        catch (YamlDotNet.Core.YamlException)
        {
            throw new GitSourceException(UnreadableChartMessage);
        }
        if (yaml.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode chart
            || !chart.Children.TryGetValue(new YamlScalarNode(DependenciesKey), out var node)
            || node is not YamlSequenceNode { Children.Count: > 0 })
            return;
        var charts = Path.Combine(root, ChartsDirectory);
        if (!Directory.Exists(charts) || !Directory.EnumerateFileSystemEntries(charts).Any())
            throw new GitSourceException(DependenciesMessage);
    }
}
