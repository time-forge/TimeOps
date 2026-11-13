using System.Security.Cryptography;
using TimeOps.Application.Abstractions;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Services.Servers;
using TimeOps.Sources;

namespace TimeOps.Infra.Services.SourceRepositories;

/// <summary>A library credential as Git HTTPS credentials for the source engine (decrypted in memory only).</summary>
internal static class GitCredentials
{
    private const string NoUsername = "";

    /// <summary>
    /// token → token with its optional username (empty = the host's default); username_password → the password as token.
    /// Throws <see cref="CryptographicException"/> when the secret cannot be read (keys changed, or its field is missing).
    /// </summary>
    public static SourceCredentials From(Credential credential, ISecretProtector secrets)
    {
        var secret = secrets.DecryptJson<CredentialSecret>(credential.SecretCiphertext,
            new SecretScope(credential.WorkspaceId, SecretPurposes.Credential));
        return credential.Type switch
        {
            CredentialType.Token => new SourceCredentials.HttpsToken(credential.Username ?? NoUsername, Required(secret.Token)),
            CredentialType.UsernamePassword => new SourceCredentials.HttpsToken(credential.Username ?? NoUsername, Required(secret.Password)),
            _ => throw new ArgumentOutOfRangeException(nameof(credential), credential.Type, "Not a Git HTTPS credential."),
        };
    }

    private static string Required(string? value) =>
        string.IsNullOrEmpty(value) ? throw new CryptographicException("The credential's secret has no value for its kind.") : value;
}
