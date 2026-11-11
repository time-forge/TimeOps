using System.Globalization;
using System.Text;

namespace TimeOps.Kubernetes.Resources;

/// <summary>Options of one log read (no follow: the UI polls).</summary>
public sealed record PodLogOptions(string? Container, int TailLines, int? SinceSeconds, bool Previous, bool Timestamps);

/// <summary>
/// Pod log reads. The text is passed through to the caller only: never logged, never stored. Each read is capped by
/// lines and bytes.
/// </summary>
public static class PodLogs
{
    public const int DefaultTailLines = 500;
    public const int MaxTailLines = 5000;
    /// <summary>1 MiB per read.</summary>
    public const int LimitBytes = 1024 * 1024;
    private const string LogSubresource = "/log";
    private const string TailLinesQuery = "?tailLines=";
    private const string LimitBytesQuery = "&limitBytes=";
    private const string ContainerQuery = "&container=";
    private const string SinceSecondsQuery = "&sinceSeconds=";
    private const string PreviousQuery = "&previous=true";
    private const string TimestampsQuery = "&timestamps=true";

    public static string Path(string ns, string pod, PodLogOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.TailLines);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.TailLines, MaxTailLines);
        var path = new StringBuilder(ResourceKinds.ObjectPath(ResourceKinds.Pod, ns, pod)).Append(LogSubresource);
        path.Append(TailLinesQuery).Append(options.TailLines.ToString(CultureInfo.InvariantCulture));
        path.Append(LimitBytesQuery).Append(LimitBytes.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(options.Container)) path.Append(ContainerQuery).Append(Uri.EscapeDataString(options.Container));
        if (options.SinceSeconds is { } since) path.Append(SinceSecondsQuery).Append(since.ToString(CultureInfo.InvariantCulture));
        if (options.Previous) path.Append(PreviousQuery);
        if (options.Timestamps) path.Append(TimestampsQuery);
        return path.ToString();
    }
}
