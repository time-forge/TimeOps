using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace TimeOps.Infra.Security;

/// <summary>
/// Data Protection writes each key's secret through this encryptor, so the key ring in the database is ciphertext
/// under the master key (envelope encryption: docs/superpowers/specs/2026-11-23-master-key-design.md).
/// </summary>
public sealed class MasterKeyXmlEncryptor(IMasterKeySource keys) : IXmlEncryptor
{
    public static readonly XNamespace Namespace = "https://timeops.io/data-protection/master-key/v1";
    public static readonly XName EncryptedElement = Namespace + "encryptedKey";
    public static readonly XName KeyIdAttribute = "masterKeyId";

    /// <summary>Binds payloads to this use: a master-key payload made for something else does not decrypt here.</summary>
    internal static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("TimeOps.DataProtection.KeyRing.v1");

    private const string Note = " This key is encrypted with the TimeOps master key (" + EncryptionOptions.MasterKeySetting + "). ";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var key = keys.Get();
        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var payload = MasterKeyCipher.Encrypt(key, plaintext, AssociatedData);
        var element = new XElement(EncryptedElement,
            new XAttribute(KeyIdAttribute, key.Id),
            new XComment(Note),
            Convert.ToBase64String(payload));
        return new EncryptedXmlInfo(element, typeof(MasterKeyXmlDecryptor));
    }
}

/// <summary>
/// Created by Data Protection from the type name stored next to each encrypted key (constructor with
/// <see cref="IServiceProvider"/>), and by <see cref="KeyRingProtection"/> at startup.
/// </summary>
public sealed class MasterKeyXmlDecryptor : IXmlDecryptor
{
    private readonly IMasterKeySource _keys;

    public MasterKeyXmlDecryptor(IServiceProvider services) : this(services.GetRequiredService<IMasterKeySource>())
    {
    }

    public MasterKeyXmlDecryptor(IMasterKeySource keys) => _keys = keys;

    public XElement Decrypt(XElement encryptedElement)
    {
        var payload = Convert.FromBase64String(encryptedElement.Value.Trim());
        var plaintext = MasterKeyCipher.Decrypt(_keys.Get(), payload, MasterKeyXmlEncryptor.AssociatedData);
        return XElement.Parse(Encoding.UTF8.GetString(plaintext));
    }
}
