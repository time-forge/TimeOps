using System.Text.Json;

namespace TimeOps.Application.Abstractions;

/// <summary>
/// Binds ciphertext to its workspace and purpose: copied elsewhere, it does not decrypt. What belongs to a user instead of
/// a workspace passes the user's id (<see cref="SecretPurposes.TwoFactorKey"/>).
/// </summary>
public readonly record struct SecretScope(Guid WorkspaceId, string Purpose);

public static class SecretPurposes
{
    /// <summary>Server credentials (password or private key).</summary>
    public const string Credential = "credential";

    /// <summary>Kubeconfig of an imported cluster (cluster-admin client certificate or token).</summary>
    public const string Kubeconfig = "kubeconfig";

    /// <summary>YAML source of an application and of its runs (may hold Secret manifests).</summary>
    public const string AppYaml = "app-yaml";

    /// <summary>Helm values of an application and of its runs (charts take passwords as values).</summary>
    public const string AppValues = "app-values";

    /// <summary>Value of a workspace secret (<c>workspace_secrets</c>).</summary>
    public const string WorkspaceSecret = "workspace-secret";

    /// <summary>Token of a source repository (<c>source_repositories</c>).</summary>
    public const string SourceToken = "source-token";

    /// <summary>Compose file of a Docker application and of its runs (may hold passwords).</summary>
    public const string DockerCompose = "docker-compose";

    /// <summary>Secret input values of a Docker template application and of its runs (typed or generated, no workspace secret).</summary>
    public const string DockerTemplateValues = "docker-template-values";

    /// <summary>Key of a user's authenticator app (<c>user_two_factor</c>); the scope holds the user id.</summary>
    public const string TwoFactorKey = "two-factor-key";
}

/// <summary>
/// The only way to encrypt secrets (.claude/rules/backend.md "Secrets"). Ciphertext is versioned
/// (<c>&lt;scheme&gt;:&lt;payload&gt;</c>) so the algorithm can change without breaking stored rows.
/// </summary>
public interface ISecretProtector
{
    string Encrypt(string plaintext, SecretScope scope);

    string Decrypt(string ciphertext, SecretScope scope);
}

public static class SecretProtectorJsonExtensions
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string EncryptJson<T>(this ISecretProtector protector, T value, SecretScope scope) =>
        protector.Encrypt(JsonSerializer.Serialize(value, Options), scope);

    public static T DecryptJson<T>(this ISecretProtector protector, string ciphertext, SecretScope scope) =>
        JsonSerializer.Deserialize<T>(protector.Decrypt(ciphertext, scope), Options)
        ?? throw new InvalidOperationException("Decrypted secret is empty.");
}
