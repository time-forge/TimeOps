using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>copy</c> (Ansible <c>ansible.builtin.copy</c> with <c>content</c>): writes <c>content</c> to <c>dest</c> with
/// <c>mode</c>. Compares the sha256 and mode first; writes to a temp file in the same directory, then renames. The diff
/// names the path only, never the content.
/// </summary>
public sealed partial class CopyModule : IModule
{
    public const string ModuleName = "copy";
    public const string DestVariable = "TIMEOPS_MODULE_DEST";
    /// <summary>Base64 of the content: shell command substitution would drop trailing newlines.</summary>
    public const string ContentVariable = "TIMEOPS_MODULE_CONTENT";
    public const string ModeVariable = "TIMEOPS_MODULE_MODE";
    /// <summary>UTF-8 bytes: the content's base64 travels in one environment string, which Linux caps at 128 KiB.</summary>
    public const int MaxContentBytes = 65536;
    /// <summary>A new file without `mode` is private: it may hold a secret.</summary>
    public const string NewFileMode = "600";

    private const string ContentArg = "content";
    private const string DestArg = "dest";
    private const string ModeArg = "mode";
    private const string Missing = "missing";
    private const string CreateFormat = "create {0}";
    private const string UpdateFormat = "update {0} ({1})";
    private const string ContentChange = "content";
    private const string ModeChange = "mode";
    private const string ChangeSeparator = ", ";

    private const string ReadScript =
        "if [ -f \"$TIMEOPS_MODULE_DEST\" ]; then printf '%s %s\\n' \"$(sha256sum < \"$TIMEOPS_MODULE_DEST\" | cut -d' ' -f1)\" "
        + "\"$(stat -c %a \"$TIMEOPS_MODULE_DEST\")\"; else echo missing; fi";
    private const string ApplyScript =
        "t=$(mktemp \"$(dirname \"$TIMEOPS_MODULE_DEST\")/.timeops.XXXXXX\") || exit 1; "
        + "if printf '%s' \"$TIMEOPS_MODULE_CONTENT\" | base64 -d > \"$t\" && chmod \"$TIMEOPS_MODULE_MODE\" \"$t\" && mv -f \"$t\" \"$TIMEOPS_MODULE_DEST\"; "
        + "then exit 0; else rm -f \"$t\"; exit 1; fi";

    public static class Phases
    {
        public const string Read = "read";
        public const string Apply = "apply";
    }

    public sealed record Args(string Content, string Dest, string? Mode);

    [GeneratedRegex("^0?([0-7]{3})$")]
    private static partial Regex ModeRegex();

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(ContentArg, DestArg, ModeArg);
        if (!args.Has(ContentArg)) throw args.Error(ContentArg, "is required");
        var mode = args.OptionalString(ModeArg);
        if (mode is not null && ModeRegex().Match(mode) is not { Success: true }) throw args.Error(ModeArg, "must be an octal mode like \"0644\"");
        return new Args(args.OptionalString(ContentArg) ?? "", args.RequiredString(DestArg), mode is null ? null : ModeRegex().Match(mode).Groups[1].Value);
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var dest = ModulePaths.Absolute(expand(args.Dest), DestArg);
        var content = expand(args.Content);
        if (Encoding.UTF8.GetByteCount(content) > MaxContentBytes) throw new ModuleFailedException($"`content` is larger than {MaxContentBytes} bytes");
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

        var before = await ReadAsync(shell, dest, ct);
        var diff = Diff(before, sha, args.Mode, dest);
        if (diff is null) return new ModuleResult(Changed: false);
        if (checkMode) return new ModuleResult(Changed: true, Diff: diff);

        var env = new Dictionary<string, string>
        {
            [DestVariable] = dest,
            [ContentVariable] = Convert.ToBase64String(Encoding.UTF8.GetBytes(content)),
            // No `mode`: keep the existing file's mode; a new file is private.
            [ModeVariable] = args.Mode ?? before?.Mode ?? NewFileMode,
        };
        var (exit, _) = await shell.RunAsync(Phases.Apply, ApplyScript, env, ct);
        if (exit != 0) throw new ModuleFailedException($"writing {dest} exited with {exit}");

        if (Diff(await ReadAsync(shell, dest, ct), sha, args.Mode, dest) is not null)
            throw new ModuleFailedException($"{dest} still differs after writing it");
        return new ModuleResult(Changed: true, Diff: diff);
    }

    /// <summary>Null when the file already has this content (and mode, when one is asked for).</summary>
    private static string? Diff((string Sha, string Mode)? current, string sha, string? mode, string dest)
    {
        if (current is null) return string.Format(System.Globalization.CultureInfo.InvariantCulture, CreateFormat, dest);
        var changes = new List<string>();
        if (current.Value.Sha != sha) changes.Add(ContentChange);
        if (mode is not null && current.Value.Mode != mode) changes.Add(ModeChange);
        return changes.Count == 0 ? null
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, UpdateFormat, dest, string.Join(ChangeSeparator, changes));
    }

    private static async Task<(string Sha, string Mode)?> ReadAsync(IModuleShell shell, string dest, CancellationToken ct)
    {
        var (exit, output) = await shell.RunAsync(Phases.Read, ReadScript, new Dictionary<string, string> { [DestVariable] = dest }, ct);
        var line = output.Trim();
        if (exit != 0) throw new ModuleFailedException($"reading {dest} exited with {exit}");
        if (line == Missing) return null;
        var parts = line.Split(' ');
        if (parts.Length != 2) throw new ModuleFailedException($"unexpected state of {dest}: '{line}'");
        return (parts[0], parts[1].TrimStart('0').PadLeft(3, '0'));
    }
}
