using Microsoft.Extensions.Options;

namespace TimeOps.Infra.Security;

/// <summary>
/// Where the master key comes from. Today the <c>Encryption</c> settings (<see cref="ConfiguredMasterKeySource"/>);
/// a KMS, Vault or an OS keychain later are other implementations, nothing else changes.
/// </summary>
public interface IMasterKeySource
{
    /// <summary>The key; throws with the settings' problem when it is missing or invalid.</summary>
    MasterKey Get();
}

/// <summary>Reads <see cref="EncryptionOptions"/> once. Never generates a key.</summary>
public sealed class ConfiguredMasterKeySource(IOptions<EncryptionOptions> options) : IMasterKeySource
{
    private readonly Lazy<MasterKey> _key = new(() => Load(options.Value));

    public MasterKey Get() => _key.Value;

    private static MasterKey Load(EncryptionOptions options)
    {
        if (options.Problem() is { } problem) throw new InvalidOperationException(problem);
        MasterKey? key;
        var read = string.IsNullOrWhiteSpace(options.MasterKey)
            ? MasterKey.TryReadFile(options.MasterKeyFile!, out key, out _)
            : MasterKey.TryParse(options.MasterKey, out key, out _);
        // Only when the file changed between the check and the read.
        return read ? key! : throw new InvalidOperationException(options.Problem());
    }
}
