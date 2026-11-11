using TimeOps.Application.Abstractions;

namespace TimeOps.Application.Features.Apps;

/// <summary>An application's (or run's) YAML and Helm values in plaintext: in memory only, never stored or logged.</summary>
/// <param name="Unreadable">The stored ciphertext does not decrypt (encryption keys changed): both texts are null.</param>
public sealed record AppSourceText(string? Yaml, string? ValuesYaml, bool Unreadable = false)
{
    public static readonly AppSourceText UnreadableSource = new(null, null, Unreadable: true);
}

/// <summary>
/// Encrypts and decrypts application sources (<c>ISecretProtector</c>, purposes <c>app-yaml</c> / <c>app-values</c>,
/// scoped to the workspace). The text is kept byte for byte: no trimming, no newline or encoding normalization.
/// </summary>
public static class AppSourceProtection
{
    /// <summary>Ciphertext of the YAML and values; empty or whitespace-only values are stored as none.</summary>
    public static (string? YamlCiphertext, string? ValuesCiphertext) Protect(this ISecretProtector secrets, Guid workspaceId, string? yaml,
        string? valuesYaml) =>
        (Encrypt(secrets, workspaceId, SecretPurposes.AppYaml, string.IsNullOrEmpty(yaml) ? null : yaml),
            Encrypt(secrets, workspaceId, SecretPurposes.AppValues, string.IsNullOrWhiteSpace(valuesYaml) ? null : valuesYaml));

    /// <summary>
    /// The plaintext, or <see cref="AppSourceText.UnreadableSource"/> when either value does not decrypt: the application
    /// stays usable (the user pastes the source again, or uninstalls / deletes it) and ciphertext never shows as YAML.
    /// </summary>
    public static AppSourceText Reveal(this ISecretProtector secrets, Guid workspaceId, string? yamlCiphertext, string? valuesCiphertext)
    {
        try
        {
            return new AppSourceText(Decrypt(secrets, workspaceId, SecretPurposes.AppYaml, yamlCiphertext),
                Decrypt(secrets, workspaceId, SecretPurposes.AppValues, valuesCiphertext));
        }
        catch (Exception)
        {
            // The exception says nothing useful to a user and could name internals: the flag is enough.
            return AppSourceText.UnreadableSource;
        }
    }

    private static string? Encrypt(ISecretProtector secrets, Guid workspaceId, string purpose, string? text) =>
        text is null ? null : secrets.Encrypt(text, new SecretScope(workspaceId, purpose));

    private static string? Decrypt(ISecretProtector secrets, Guid workspaceId, string purpose, string? ciphertext) =>
        ciphertext is null ? null : secrets.Decrypt(ciphertext, new SecretScope(workspaceId, purpose));
}
