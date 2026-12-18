namespace TimeOps.Kubernetes.Rendering;

/// <summary>Configuration section <c>Kubernetes</c>.</summary>
public sealed class HelmOptions
{
    public const string Section = "Kubernetes";
    public const string DefaultHelmPath = "helm";
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 900;
    public const long DefaultMaxOutputBytes = 64L * 1024 * 1024;
    public const long MinOutputLimitBytes = 1024 * 1024;
    /// <summary>The output is kept in one buffer, which holds at most 2 GiB.</summary>
    public const long MaxOutputLimitBytes = 1024L * 1024 * 1024;

    /// <summary>The helm binary; a bare name is looked up on PATH. Never downloaded automatically.</summary>
    public string HelmPath { get; set; } = DefaultHelmPath;

    /// <summary>Limit for one <c>helm template</c> (chart download included).</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Limit for what one <c>helm template</c> prints (SEC-57): a chart decides its size, the render holds it in memory.</summary>
    public long MaxOutputBytes { get; set; } = DefaultMaxOutputBytes;
}
