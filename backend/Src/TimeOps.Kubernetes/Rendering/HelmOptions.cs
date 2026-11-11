namespace TimeOps.Kubernetes.Rendering;

/// <summary>Configuration section <c>Kubernetes</c>.</summary>
public sealed class HelmOptions
{
    public const string Section = "Kubernetes";
    public const string DefaultHelmPath = "helm";
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 900;

    /// <summary>The helm binary; a bare name is looked up on PATH. Never downloaded automatically.</summary>
    public string HelmPath { get; set; } = DefaultHelmPath;

    /// <summary>Limit for one <c>helm template</c> (chart download included).</summary>
    public int TimeoutSeconds { get; set; } = 120;
}
