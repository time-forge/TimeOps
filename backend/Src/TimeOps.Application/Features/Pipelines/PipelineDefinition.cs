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
    IReadOnlyList<PipelineStep> Steps)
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

/// <param name="Type">One of <see cref="PipelineStepTypes"/>.</param>
public abstract record PipelineStep(string Name, string Type);

/// <summary>One image from one source.</summary>
public sealed record PipelineBuildStep(string Name, string Source, string Context, string Dockerfile, string Image)
    : PipelineStep(Name, PipelineStepTypes.Build);

/// <summary>Sets a variable to the run's tag, then applies Docker applications of the pipeline's host in order.</summary>
/// <param name="Variable">Null = only apply the applications again.</param>
/// <param name="Apps">Their names.</param>
public sealed record PipelineDeployStep(string Name, PipelineVariable? Variable, IReadOnlyList<string> Apps)
    : PipelineStep(Name, PipelineStepTypes.Deploy);

/// <param name="Group">Name of the variable group.</param>
public sealed record PipelineVariable(string Group, string Name);

/// <summary>The values of a step's <c>type</c>.</summary>
public static class PipelineStepTypes
{
    public const string Build = "build";
    public const string Deploy = "deploy";
}

/// <summary>An invalid pipeline file; the message is shown under the editor, <see cref="Line"/> is marked in it.</summary>
public sealed class PipelineFormatException(string message, int? line, Exception? inner = null) : Exception(message, inner)
{
    public int? Line { get; } = line;
}
