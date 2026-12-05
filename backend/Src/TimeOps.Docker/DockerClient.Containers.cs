using System.Globalization;
using System.Text;

namespace TimeOps.Docker;

/// <summary>Container operations of a Docker host, independent of compose projects (any container the daemon runs).</summary>
public sealed partial class DockerClient
{
    /// <summary>The most log text one read returns (the end is kept).</summary>
    public const int MaxLogBytes = 1024 * 1024;

    public const int MaxTailLines = 5000;

    private const string ContainerMissingMessage = "No container '{0}' on the Docker host.";
    private const string NoSuchContainerMessage = "No such container on the Docker host.";

    /// <summary>The last lines of a container's log (stdout and stderr merged), at most <see cref="MaxLogBytes"/>.</summary>
    /// <exception cref="DockerCommandException"><see cref="DockerFailure.ContainerMissing"/> when there is no such container.</exception>
    public async Task<ContainerLog> ContainerLogsAsync(string container, ContainerLogOptions options, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.TailLines, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.TailLines, MaxTailLines, nameof(options));
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DockerScripts.ContainerVariable] = container,
            [DockerScripts.TailVariable] = options.TailLines.ToString(CultureInfo.InvariantCulture),
            [DockerScripts.MaxBytesVariable] = (MaxLogBytes + 1).ToString(CultureInfo.InvariantCulture),
        };
        if (options.SinceSeconds is { } since) variables[DockerScripts.SinceVariable] = since.ToString(CultureInfo.InvariantCulture);
        if (options.Timestamps) variables[DockerScripts.TimestampsVariable] = "1";

        string output;
        try
        {
            output = await RunCollectingAsync(Operations.ContainerLogs, DockerScripts.ContainerLogs, variables, project: false, commandTimeout, ct,
                compose: false);
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ContainerMissing)
        {
            throw new DockerCommandException(DockerFailure.ContainerMissing,
                string.Format(CultureInfo.InvariantCulture, ContainerMissingMessage, container));
        }
        return CutLog(output);
    }

    /// <summary>The script sends one byte more than the limit: more means the start was cut (drop the partial first line).</summary>
    internal static ContainerLog CutLog(string output)
    {
        if (Encoding.UTF8.GetByteCount(output) <= MaxLogBytes) return new ContainerLog(output, false);
        var newline = output.IndexOf('\n');
        return new ContainerLog(newline >= 0 ? output[(newline + 1)..] : output, true);
    }
}
