using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Security;

/// <summary>
/// Startup step, right after migrations and before anything reads the key ring (an adapter over
/// <see cref="AppDbContext"/> like the database initializer, not a business service):
/// <list type="number">
/// <item>encrypts every key that is still plain XML (databases from before the master key) with the master key;</item>
/// <item>decrypts every key once, so a wrong master key stops the start with both key ids instead of Data Protection
/// silently skipping the keys (and creating a new one) while every stored secret becomes unreadable.</item>
/// </list>
/// Idempotent. Logs counts and key ids only, never key material.
/// </summary>
public sealed class KeyRingProtection(AppDbContext db, IMasterKeySource keys, ILogger<KeyRingProtection> logger)
{
    /// <summary>Data Protection's markup (Microsoft.AspNetCore.DataProtection XmlConstants).</summary>
    private static readonly XNamespace DataProtectionNamespace = "http://schemas.asp.net/2015/03/dataProtection";
    public static readonly XName RequiresEncryptionAttribute = DataProtectionNamespace + "requiresEncryption";
    public static readonly XName EncryptedSecretElement = DataProtectionNamespace + "encryptedSecret";
    public static readonly XName DecryptorTypeAttribute = "decryptorType";

    private const string Unreadable =
        "Data Protection key {0} cannot be read with the configured master key: {1}";

    public async Task ProtectAsync(CancellationToken ct)
    {
        var key = keys.Get();
        var encryptor = new MasterKeyXmlEncryptor(keys);
        var decryptor = new MasterKeyXmlDecryptor(keys);
        var rows = await db.DataProtectionKeys.ToListAsync(ct);
        var protectedNow = 0;

        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.Xml)) continue;
            XElement xml;
            try
            {
                xml = XElement.Parse(row.Xml);
            }
            catch (XmlException e)
            {
                throw new InvalidOperationException(string.Format(null, Unreadable, row.FriendlyName, e.Message), e);
            }

            foreach (var encrypted in OurEncryptedElements(xml))
            {
                try
                {
                    decryptor.Decrypt(encrypted);
                }
                catch (Exception e) when (e is CryptographicException or FormatException)
                {
                    throw new InvalidOperationException(string.Format(null, Unreadable, row.FriendlyName, e.Message), e);
                }
            }

            var plain = xml.DescendantsAndSelf().Where(RequiresEncryption).ToList();
            if (plain.Count == 0) continue;

            foreach (var element in plain)
            {
                // The same wrapper Data Protection writes when an IXmlEncryptor is configured.
                var info = encryptor.Encrypt(new XElement(element));
                element.ReplaceWith(new XElement(EncryptedSecretElement,
                    new XAttribute(DecryptorTypeAttribute, info.DecryptorType.AssemblyQualifiedName!),
                    info.EncryptedElement));
            }

            row.Xml = xml.ToString(SaveOptions.DisableFormatting);
            protectedNow++;
        }

        if (protectedNow > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Protected {Count} Data Protection keys with master key {MasterKeyId}: they were stored unencrypted",
                protectedNow, key.Id);
        }

        logger.LogInformation("Key ring: {Count} keys, protected with master key {MasterKeyId}", rows.Count, key.Id);
    }

    private static bool RequiresEncryption(XElement element) =>
        string.Equals((string?)element.Attribute(RequiresEncryptionAttribute), bool.TrueString, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<XElement> OurEncryptedElements(XElement xml) =>
        xml.Descendants(EncryptedSecretElement)
            .Where(e => ((string?)e.Attribute(DecryptorTypeAttribute))?.StartsWith(typeof(MasterKeyXmlDecryptor).FullName!, StringComparison.Ordinal) == true)
            .Select(e => e.Element(MasterKeyXmlEncryptor.EncryptedElement))
            .OfType<XElement>()
            .ToList();
}
