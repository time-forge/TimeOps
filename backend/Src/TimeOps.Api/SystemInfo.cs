using System.Reflection;
using TimeOps.Contracts.Systems;

namespace TimeOps.Api;

/// <summary>
/// What <c>GET /system</c> answers, read once from this assembly when first asked. A fact of this process: never put in
/// <c>ICacheService</c>, whose Redis provider is shared by replicas that may run different versions during an upgrade.
/// </summary>
internal static class SystemInfo
{
    private const char CommitSeparator = '+';

    /// <summary>The version the build set (<c>-p:Version</c>) and the commit it added after <c>+</c> (<c>SourceRevisionId</c>).</summary>
    public static SystemInfoResponse Current { get; } = new(ParseVersion(
        typeof(SystemInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty));

    public static VersionInfo ParseVersion(string informationalVersion)
    {
        var parts = informationalVersion.Split(CommitSeparator, 2);
        var commit = parts.Length == 2 && parts[1].Length > 0 ? parts[1] : null;
        return new VersionInfo(parts[0], commit);
    }
}
