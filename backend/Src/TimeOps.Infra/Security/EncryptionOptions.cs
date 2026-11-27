namespace TimeOps.Infra.Security;

/// <summary>
/// Configuration section <c>Encryption</c>: the master key that encrypts Data Protection's key ring in the database
/// (docs/superpowers/specs/2026-11-23-master-key-design.md). TimeOps never creates the key: without it the Api does not
/// start. On Kubernetes it comes from a Secret through the environment variable <c>Encryption__MasterKey</c>.
/// </summary>
public sealed class EncryptionOptions
{
    public const string Section = "Encryption";

    /// <summary>The setting's full name, for messages and hosts (<c>Encryption:MasterKey</c>).</summary>
    public const string MasterKeySetting = Section + ":" + nameof(MasterKey);

    /// <summary>The master key: 32 random bytes as Base64 (<c>openssl rand -base64 32</c>, 44 characters).</summary>
    public string? MasterKey { get; set; }

    private const string Missing =
        $"{Section}:{nameof(MasterKey)} is required: the master key that protects TimeOps' encryption keys. " +
        "Create one with `openssl rand -base64 32` and keep a copy apart from the database (without it no stored " +
        "secret can be read). On a development machine copy appsettings.Sample.json to appsettings.json " +
        "(ignored by Git) and put it there; elsewhere set the environment variable " +
        "Encryption__MasterKey (on Kubernetes from a Secret, valueFrom.secretKeyRef). Existing keys in the " +
        "database are protected on the first start with a master key.";

    /// <summary>What is wrong with the setting, or null. Never returns or logs the key.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(MasterKey)) return Missing;
        return Security.MasterKey.TryParse(MasterKey, out _, out var problem) ? null : $"{Section}:{nameof(MasterKey)} {problem}";
    }
}
