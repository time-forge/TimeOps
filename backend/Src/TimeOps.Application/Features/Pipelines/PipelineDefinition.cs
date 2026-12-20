using System.Globalization;
using System.Text.RegularExpressions;

namespace TimeOps.Application.Features.Pipelines;

/// <summary>A parsed pipeline file; everything is checked except that the names exist in the workspace.</summary>
/// <param name="DockerHost">Name of the Docker host that builds (and runs) the images.</param>
/// <param name="Tag">The tag of every image of a run, with <c>${{ run.number }}</c> in it: use <see cref="TagFor"/>.</param>
public sealed partial record PipelineDefinition(
    string Name,
    string DockerHost,
    string Tag,
    IReadOnlyList<PipelineSource> Sources,
    IReadOnlyList<PipelineBuildStep> Steps)
{
    public const string RunNumber = "${{ run.number }}";

    [GeneratedRegex(@"\$\{\{\s*run\.number\s*\}\}")]
    internal static partial Regex RunNumberExpression();

    public string TagFor(int runNumber) => RunNumberExpression().Replace(Tag, runNumber.ToString(CultureInfo.InvariantCulture));
}

/// <param name="Name">What steps call it.</param>
/// <param name="Repository">Name of a connected repository.</param>
/// <param name="Branch">Null = the repository's default branch.</param>
public sealed record PipelineSource(string Name, string Repository, string? Branch);

/// <summary>A <see cref="PipelineStepTypes.Build"/> step: one image from one source.</summary>
public sealed record PipelineBuildStep(string Name, string Source, string Context, string Dockerfile, string Image);

/// <summary>The values of a step's <c>type</c>.</summary>
public static class PipelineStepTypes
{
    public const string Build = "build";

    /// <summary>Phase 2 of the spec: known, and refused with a message of its own.</summary>
    public const string Deploy = "deploy";
}

/// <summary>An invalid pipeline file; the message is shown under the editor, <see cref="Line"/> is marked in it.</summary>
public sealed class PipelineFormatException(string message, int? line, Exception? inner = null) : Exception(message, inner)
{
    public int? Line { get; } = line;
}
