using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Credentials;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Credentials;

public sealed class CredentialService(
    ICredentialRepository credentials,
    IServerRepository servers,
    ISourceRepositoryRepository sourceRepositories,
    IWorkspaceRepository workspaces,
    ISecretProtector secrets,
    IAuditService audit,
    TimeProvider time,
    IValidator<CreateCredentialRequest> createValidator,
    IValidator<UpdateCredentialRequest> updateValidator) : ICredentialService
{
    private const string PasswordField = "password";
    private const string TokenField = "token";
    private const string PrivateKeyField = "private key";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<CredentialResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var library = await credentials.ListLibraryAsync(workspaceId, ct);
        var usages = await UsagesByCredentialAsync(workspaceId, library.Select(c => c.Id).ToList(), ct);
        return library.Select(c => c.ToResponse(usages.GetValueOrDefault(c.Id, []))).ToList();
    }

    public async Task<Result<CredentialResponse>> GetAsync(Guid workspaceId, Guid credentialId, CancellationToken ct)
    {
        var credential = await FindLibraryAsync(workspaceId, credentialId, ct);
        if (credential is null) return CredentialErrors.NotFound(credentialId);
        return credential.ToResponse(await UsagesAsync(workspaceId, credentialId, ct));
    }

    public async Task<Result<CredentialResponse>> CreateAsync(Guid workspaceId, CreateCredentialRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var name = request.Name.Trim();
        if (await credentials.NameExistsAsync(workspaceId, name, ct)) return CredentialErrors.NameTaken(name);

        var type = request.Kind.ToDomain();
        var secret = Encrypt(workspaceId, type, request.Password, request.Token, request.PrivateKey, request.Passphrase);
        if (secret.IsFailed) return secret.ToResult();
        var (ciphertext, algorithm, fingerprint) = secret.Value;
        var credential = Credential.Library(workspaceId, name, type, ciphertext, algorithm, fingerprint, request.Description,
            type == CredentialType.SshKey ? null : request.Username, Now);
        await credentials.AddAsync(credential, ct);
        await credentials.SaveChangesAsync(ct);
        await audit.RecordAsync(CredentialAudit.Created(credential, CredentialAudit.Sources.Library), ct);
        return credential.ToResponse([]);
    }

    public async Task<Result<CredentialResponse>> UpdateAsync(Guid workspaceId, Guid credentialId, UpdateCredentialRequest request,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var credential = await FindLibraryAsync(workspaceId, credentialId, ct);
        if (credential is null) return CredentialErrors.NotFound(credentialId);
        if (credential.IsWorkspaceKey) return CredentialErrors.WorkspaceKey;
        // A username, once set, cannot be cleared (Git would log in as someone else). Credentials saved from the server
        // form have none (servers use their own SSH user) and may stay without one.
        if (credential.Type == CredentialType.UsernamePassword && credential.Username is not null && string.IsNullOrWhiteSpace(request.Username))
            return CredentialErrors.UsernameRequired;

        // Null keeps the stored secret: an omitted field must never drop a credential silently.
        var secretChanged = credential.Type switch
        {
            CredentialType.UsernamePassword => !string.IsNullOrEmpty(request.Password),
            CredentialType.Token => !string.IsNullOrEmpty(request.Token),
            _ => !string.IsNullOrEmpty(request.PrivateKey),
        };
        if (secretChanged)
        {
            var secret = Encrypt(workspaceId, credential.Type, request.Password, request.Token, request.PrivateKey, request.Passphrase);
            if (secret.IsFailed) return secret.ToResult();
            var (ciphertext, algorithm, fingerprint) = secret.Value;
            credential.Replace(credential.Type, ciphertext, algorithm, fingerprint, Now);
        }
        var (description, username) = (credential.Description, credential.Username);
        credential.UpdateDetails(request.Description, credential.Type == CredentialType.SshKey ? null : request.Username, Now);
        await credentials.SaveChangesAsync(ct);
        List<string> changed = [];
        if (credential.Description != description) changed.Add(CredentialAudit.Fields.Description);
        if (credential.Username != username) changed.Add(CredentialAudit.Fields.Username);
        if (secretChanged) changed.Add(CredentialAudit.Fields.Secret);
        await audit.RecordAsync(CredentialAudit.Updated(credential, changed), ct);
        return credential.ToResponse(await UsagesAsync(workspaceId, credentialId, ct));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid credentialId, CancellationToken ct)
    {
        var credential = await FindLibraryAsync(workspaceId, credentialId, ct);
        if (credential is null) return CredentialErrors.NotFound(credentialId);
        if (credential.IsWorkspaceKey) return CredentialErrors.WorkspaceKey;
        if (await UsagesAsync(workspaceId, credentialId, ct) is { Count: > 0 } usages)
            return CredentialErrors.InUse(credential.Name!, usages.Select(u => u.Name));
        credentials.Delete(credential);
        await credentials.SaveChangesAsync(ct);
        await audit.RecordAsync(CredentialAudit.Deleted(credential), ct);
        return Result.Ok();
    }

    /// <summary>A credential of the library (named, or the TimeOps key); private ones are "not found" here.</summary>
    private async Task<Credential?> FindLibraryAsync(Guid workspaceId, Guid credentialId, CancellationToken ct) =>
        await credentials.FindAsync(workspaceId, credentialId, ct) is { } credential && (!credential.IsPrivate || credential.IsWorkspaceKey)
            ? credential
            : null;

    private async Task<IReadOnlyList<CredentialUsageResponse>> UsagesAsync(Guid workspaceId, Guid credentialId, CancellationToken ct) =>
        (await UsagesByCredentialAsync(workspaceId, [credentialId], ct)).GetValueOrDefault(credentialId, []);

    /// <summary>Who uses each credential: two queries for any number of credentials (servers first, then repositories).</summary>
    private async Task<Dictionary<Guid, IReadOnlyList<CredentialUsageResponse>>> UsagesByCredentialAsync(Guid workspaceId,
        IReadOnlyCollection<Guid> credentialIds, CancellationToken ct)
    {
        var usages = (await servers.ListUsingCredentialsAsync(workspaceId, credentialIds, ct))
            .Select(s => (CredentialId: s.CredentialId, Usage: new CredentialUsageResponse(CredentialUsageType.Server, s.Id, s.Name)))
            .Concat((await sourceRepositories.ListUsingCredentialsAsync(workspaceId, credentialIds, ct))
                .Select(r => (CredentialId: r.CredentialId!.Value,
                    Usage: new CredentialUsageResponse(CredentialUsageType.SourceRepository, r.Id, r.Name))));
        return usages.GroupBy(u => u.CredentialId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CredentialUsageResponse>)g.Select(u => u.Usage).ToList());
    }

    /// <summary>The kind's secret, encrypted (purpose credential); an SSH key is parsed first (algorithm, fingerprint).</summary>
    private Result<(string Ciphertext, string? Algorithm, string? Fingerprint)> Encrypt(Guid workspaceId, CredentialType type, string? password,
        string? token, string? privateKey, string? passphrase)
    {
        var scope = new SecretScope(workspaceId, SecretPurposes.Credential);
        switch (type)
        {
            case CredentialType.UsernamePassword:
                if (string.IsNullOrEmpty(password)) return CredentialErrors.SecretRequired(PasswordField);
                return (secrets.EncryptJson(new CredentialSecret(password, null, null), scope), null, null);
            case CredentialType.Token:
                if (string.IsNullOrEmpty(token)) return CredentialErrors.SecretRequired(TokenField);
                return (secrets.EncryptJson(new CredentialSecret(null, null, null, token), scope), null, null);
            default:
                if (string.IsNullOrEmpty(privateKey)) return CredentialErrors.SecretRequired(PrivateKeyField);
                var cleanPassphrase = string.IsNullOrEmpty(passphrase) ? null : passphrase;
                try
                {
                    var key = SshKeyInspector.Inspect(privateKey, cleanPassphrase);
                    return (secrets.EncryptJson(new CredentialSecret(null, privateKey, cleanPassphrase), scope), key.Algorithm, key.Fingerprint);
                }
                catch (SshConnectException error)
                {
                    return CredentialErrors.InvalidKey(error.Message);
                }
        }
    }
}
