namespace TimeOps.Builds;

/// <summary>
/// One image build: the directory <see cref="ContextPath"/> (with its Dockerfile) built and tagged <see cref="ImageTag"/>.
/// Values are plain (already decrypted); the engine never stores them. Rules: <see cref="BuildRequestValidator"/>.
/// </summary>
public sealed record BuildRequest(string ContextPath, string ImageTag)
{
    public const string DefaultDockerfile = "Dockerfile";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(30);
    public const long DefaultMaxContextBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Relative to <see cref="ContextPath"/>, inside it.</summary>
    public string DockerfilePath { get; init; } = DefaultDockerfile;

    /// <summary>The stage to build (<c>--target</c>); null = the last one.</summary>
    public string? Target { get; init; }

    /// <summary>One platform, e.g. <c>linux/amd64</c>; null = the host's.</summary>
    public string? Platform { get; init; }

    /// <summary>
    /// Not secret: build args end up in the image history and in docker's command line on the host (visible in <c>ps</c>).
    /// Use <see cref="Secrets"/> for passwords. Trailing line breaks of a value are dropped.
    /// </summary>
    public IReadOnlyDictionary<string, string> BuildArgs { get; init; } = new Dictionary<string, string>();

    /// <summary>Id → value, read in the Dockerfile with <c>RUN --mount=type=secret,id=&lt;id&gt;</c>. Masked in the log.</summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Key → value written on the image (<c>--label</c>): who built it and from what. Keys are lower-case reverse-DNS
    /// (<c>io.timeops.build</c>, <c>org.opencontainers.image.revision</c>); values one line. Not secret: anyone who can
    /// inspect the image reads them.
    /// </summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new Dictionary<string, string>();

    public BuildOutput Output { get; init; } = BuildOutput.Load;

    /// <summary>
    /// The registry login used to push (<see cref="BuildOutput.Push"/> only); its password is masked in the log. The build
    /// itself does not use it: base images come from public registries or the daemon user's own login.
    /// </summary>
    public RegistryLogin? Registry { get; init; }

    public bool NoCache { get; init; }

    /// <summary>Always pull the base images (<c>--pull</c>).</summary>
    public bool Pull { get; init; }

    public TimeSpan Timeout { get; init; } = DefaultTimeout;

    /// <summary>Uncompressed size limit of the packed context (after <c>.dockerignore</c>).</summary>
    public long MaxContextBytes { get; init; } = DefaultMaxContextBytes;
}

public enum BuildOutput
{
    /// <summary>Into the host's Docker (<c>--load</c>): a compose app on that host can use it right away.</summary>
    Load,

    /// <summary>Loaded into the host's Docker as <see cref="Load"/>, then pushed to the registry named in the tag (<c>docker push</c>).</summary>
    Push,
}

/// <summary>A registry login: <see cref="Server"/> as in the image tag (<c>ghcr.io</c>, <c>registry.example.com:5000</c>).</summary>
public sealed record RegistryLogin(string Server, string Username, string Password)
{
    /// <summary>Never prints the password.</summary>
    public override string ToString() => $"RegistryLogin {{ Server = {Server}, Username = {Username} }}";
}
