using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TimeOps.Provisioning.Modules;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// A machine as module scripts see it: answers the read/apply phases of <c>copy</c>, <c>package</c>, <c>ufw</c> and the
/// <c>test</c> phase of <c>shell</c> following each module's read-output contract. Values come from the script's
/// <c>TIMEOPS_MODULE_*</c> exports, exactly as the real scripts receive them.
/// </summary>
public sealed partial class FakeMachine
{
    private const string Missing = "missing";
    private const string DefaultMode = "644";

    public ConcurrentDictionary<string, (byte[] Content, string Mode)> Files { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, bool> Packages { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, bool> UfwRules { get; } = new(StringComparer.Ordinal);
    /// <summary>missing | inactive | active.</summary>
    public string UfwStatus { get; set; } = Missing;

    [GeneratedRegex("^# timeops-module: (\\S+) (\\S+)$", RegexOptions.Multiline)]
    private static partial Regex MarkerRegex();

    // Mirrors ProvisionEngine.Script: NAME="$(printf '%s' '<base64>' | base64 -d)"; export NAME
    [GeneratedRegex("^(TIMEOPS_[A-Z0-9_]+)=\"\\$\\(printf '%s' '([A-Za-z0-9+/=]*)' \\| base64 -d\\)\"; export", RegexOptions.Multiline)]
    private static partial Regex ExportRegex();

    public static (string Module, string Phase)? Marker(string script) =>
        MarkerRegex().Match(script) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : null;

    /// <summary>The script's exported values, decoded (the engine exports every value base64-encoded).</summary>
    public static Dictionary<string, string> Exports(string script) =>
        ExportRegex().Matches(script).ToDictionary(m => m.Groups[1].Value,
            m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[2].Value)), StringComparer.Ordinal);

    public (int Exit, string Output) Answer(string module, string phase, IReadOnlyDictionary<string, string> env) => (module, phase) switch
    {
        (ShellModule.ModuleName, ShellModule.Phases.Test) => (Files.ContainsKey(env[ShellModule.PathVariable]) ? 0 : 1, ""),
        (CopyModule.ModuleName, CopyModule.Phases.Read) => (0, ReadFile(env[CopyModule.DestVariable])),
        (CopyModule.ModuleName, CopyModule.Phases.Apply) => WriteFile(env),
        (PackageModule.ModuleName, PackageModule.Phases.Read) => (0, string.Join('\n',
            env[PackageModule.NamesVariable].Split(' ').Select(n => $"{n} {(Packages.ContainsKey(n) ? "installed" : Missing)}"))),
        (PackageModule.ModuleName, PackageModule.Phases.Update) => (0, ""),
        (PackageModule.ModuleName, PackageModule.Phases.Apply) => ApplyPackages(env),
        (UfwModule.ModuleName, UfwModule.Phases.Read) => (0, string.Join('\n', new[] { $"status={UfwStatus}" }.Concat(UfwRules.Keys))),
        (UfwModule.ModuleName, UfwModule.Phases.Apply) => ApplyUfw(env),
        _ => throw new InvalidOperationException($"FakeMachine does not know {module} {phase}."),
    };

    private string ReadFile(string path) => Files.TryGetValue(path, out var file)
        ? $"{Convert.ToHexStringLower(SHA256.HashData(file.Content))} {file.Mode}"
        : Missing;

    private (int, string) WriteFile(IReadOnlyDictionary<string, string> env)
    {
        var path = env[CopyModule.DestVariable];
        var mode = env.GetValueOrDefault(CopyModule.ModeVariable) is { Length: > 0 } m ? m
            : Files.TryGetValue(path, out var existing) ? existing.Mode : DefaultMode;
        Files[path] = (Convert.FromBase64String(env[CopyModule.ContentVariable]), mode);
        return (0, "");
    }

    private (int, string) ApplyPackages(IReadOnlyDictionary<string, string> env)
    {
        foreach (var name in env[PackageModule.NamesVariable].Split(' '))
        {
            if (env[PackageModule.StateVariable] == PackageModule.StateAbsent) Packages.TryRemove(name, out _);
            else Packages[name] = true;
            if (name == UfwModule.ModuleName && UfwStatus == Missing) UfwStatus = "inactive";
        }
        return (0, "");
    }

    private (int, string) ApplyUfw(IReadOnlyDictionary<string, string> env)
    {
        if (UfwStatus == Missing) return (127, "ufw: command not found");
        switch (env[UfwModule.RuleVariable])
        {
            case UfwModule.EnableAction: UfwStatus = "active"; break;
            case UfwModule.DisableAction: UfwStatus = "inactive"; break;
            default:
                var line = $"ufw {env[UfwModule.RuleVariable]} {env[UfwModule.TargetVariable]}";
                if (env.GetValueOrDefault(UfwModule.DeleteVariable) == UfwModule.DeleteFlag) UfwRules.TryRemove(line, out _);
                else UfwRules[line] = true;
                break;
        }
        return (0, "");
    }
}
