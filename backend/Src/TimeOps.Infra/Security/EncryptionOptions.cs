namespace TimeOps.Infra.Security;

/// <summary>
/// Configuration section <c>Encryption</c>: the master key that encrypts Data Protection's key ring in the database
/// (docs/superpowers/specs/2026-11-23-master-key-design.md). Exactly one of <see cref="MasterKey"/> and
/// <see cref="MasterKeyFile"/>. TimeOps never creates the key: without it the Api does not start.
/// </summary>
public sealed class EncryptionOptions
{
    public const string Section = "Encryption";

    /// <summary>The setting's full name, for messages and hosts (<c>Encryption:MasterKey</c>).</summary>
    public const string MasterKeySetting = Section + ":" + nameof(MasterKey);

    /// <summary>The master key: 32 random bytes as Base64 (<c>openssl rand -base64 32</c>, 44 characters).</summary>
    public string? MasterKey { get; set; }

    /// <summary>A file holding the master key as Base64, or its 32 raw bytes (a mounted Secret, a Docker secret).</summary>
    public string? MasterKeyFile { get; set; }

    private const string Missing =
        $"{Section}:{nameof(MasterKey)} is required: the master key that protects TimeOps' encryption keys. " +
        "Create one with `openssl rand -base64 32` and keep a copy apart from the database (without it no stored " +
        "secret can be read). On a development machine put it in appsettings.Development.local.json " +
        "(copy appsettings.Development.local.json.example next to it; ignored by Git); elsewhere set the environment variable " +
        $"Encryption__MasterKey, or mount a file and set {Section}:{nameof(MasterKeyFile)}. Existing keys in the " +
        "database are protected on the first start with a master key.";

    private const string Both = $"Set {Section}:{nameof(MasterKey)} or {Section}:{nameof(MasterKeyFile)}, not both.";

    /// <summary>What is wrong with the settings, or null. Reads the key file, never returns or logs its content.</summary>
    public string? Problem()
    {
        var hasValue = !string.IsNullOrWhiteSpace(MasterKey);
        var hasFile = !string.IsNullOrWhiteSpace(MasterKeyFile);
        if (!hasValue && !hasFile) return Missing;
        if (hasValue && hasFile) return Both;
        return hasValue
            ? Security.MasterKey.TryParse(MasterKey!, out _, out var valueProblem) ? null : $"{Section}:{nameof(MasterKey)} {valueProblem}"
            : Security.MasterKey.TryReadFile(MasterKeyFile!, out _, out var fileProblem) ? null : $"{Section}:{nameof(MasterKeyFile)} {fileProblem}";
    }
}
