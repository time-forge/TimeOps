using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;

namespace TimeOps.Infra.Services.Credentials;

public sealed class CredentialMoveService(
    ISourceRepositoryRepository repositories,
    ICredentialRepository credentials,
    ISecretProtector secrets,
    IAuditService audit,
    TimeProvider time,
    ILogger<CredentialMoveService> logger) : ICredentialMoveService
{
    private const string NameSuffix = "-token";
    private const string Description = "Moved from the Git repository's own token.";
    private const int MaxNameAttempts = 100;
    private const string UnreadableMessage =
        "Its saved token could not be read after an upgrade (the encryption keys changed): edit the repository and pick a credential.";

    public async Task MoveLegacyTokensAsync(CancellationToken ct)
    {
        var pending = await repositories.ListWithLegacyTokenAsync(ct);
        if (pending.Count == 0) return;
        var moved = 0;
        var failed = 0;
        foreach (var repository in pending)
        {
            string token;
            try
            {
                token = secrets.Decrypt(repository.LegacyTokenCiphertext!,
                    new SecretScope(repository.WorkspaceId, SecretPurposes.SourceToken));
            }
            catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or FormatException)
            {
                // The keys changed: the token is lost either way. Drop it once and tell the user on the repository's last
                // test (instead of retrying every start). Logged without any value.
                logger.LogWarning("The token of source repository {RepositoryId} cannot be decrypted; the user must pick a credential",
                    repository.Id);
                repository.AbandonLegacyToken(UnreadableMessage, time.GetUtcNow().UtcDateTime);
                await repositories.SaveChangesAsync(ct);
                failed++;
                continue;
            }

            var name = await FreeNameAsync(repository, ct);
            if (name is null)
            {
                logger.LogWarning("No free credential name for source repository {RepositoryId}; its token was not moved", repository.Id);
                failed++;
                continue;
            }
            var ciphertext = secrets.EncryptJson(new CredentialSecret(null, null, null, token),
                new SecretScope(repository.WorkspaceId, SecretPurposes.Credential));
            var credential = Credential.Library(repository.WorkspaceId, name, CredentialType.Token, ciphertext, null, null, Description,
                repository.LegacyUsername, time.GetUtcNow().UtcDateTime);
            await credentials.AddAsync(credential, ct);
            repository.MoveLegacyToken(credential.Id);
            // One save per repository: the next name check sees this credential.
            await repositories.SaveChangesAsync(ct);
            // Startup: no user, so the actor is System.
            await audit.RecordAsync(CredentialAudit.Created(credential, CredentialAudit.Sources.Migration,
                new Dictionary<string, object?> { [CredentialAudit.Details.RepositoryId] = repository.Id }), ct);
            moved++;
        }
        logger.LogInformation("Moved {Moved} Git repository tokens into credentials ({Failed} not moved)", moved, failed);
    }

    /// <summary>"&lt;repository&gt;-token", then "-2", "-3", ... when the name is taken in the workspace.</summary>
    private async Task<string?> FreeNameAsync(SourceRepository repository, CancellationToken ct)
    {
        var baseName = repository.Name + NameSuffix;
        for (var attempt = 1; attempt <= MaxNameAttempts; attempt++)
        {
            var name = attempt == 1 ? baseName : $"{baseName}-{attempt}";
            if (!await credentials.NameExistsAsync(repository.WorkspaceId, name, ct)) return name;
        }
        return null;
    }
}
