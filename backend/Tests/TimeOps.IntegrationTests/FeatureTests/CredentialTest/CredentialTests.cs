using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Services;
using TimeOps.Contracts.Credentials;
using TimeOps.Contracts.Servers;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.CredentialTest.CredentialRequests;

namespace TimeOps.IntegrationTests.FeatureTests.CredentialTest;

/// <summary>The workspace credential library: CRUD, secrets never returned, kinds per consumer, in-use checks, legacy token move.</summary>
public sealed class CredentialTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(TestWorkspace ws) => ws.Url(CredentialEndpoints.Group);

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, UpdateCredentialRequest request) =>
        ws.Client.PutAsJsonAsync(ById(ws, id), request, TestJson.Options, Ct);

    private static async Task<IReadOnlyList<CredentialResponse>> ListAsync(TestWorkspace ws) =>
        await ApiAssert.Success<IReadOnlyList<CredentialResponse>>(await ws.Client.GetAsync(Url(ws), Ct));

    private async Task<Credential> RowAsync(Guid id)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<Credential>().AsNoTracking().SingleAsync(c => c.Id == id, Ct);
    }

    private static async Task<SourceRepositoryResponse> RepositoryAsync(TestWorkspace ws, string name, Guid? credentialId) =>
        await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(ws.Url(SourceRepositoryEndpoints.Group),
            new CreateSourceRepositoryRequest(name, $"https://github.com/org/{name}", null, credentialId), TestJson.Options, Ct));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_Token_NeverReturnsOrStoresThePlaintext()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var response = await PostAsync(ws, TokenRequest("github", "bot"));
        var body = await response.Content.ReadAsStringAsync(Ct);

        var created = await ApiAssert.Success<CredentialResponse>(response);
        Assert.Equal(CredentialKind.Token, created.Kind);
        Assert.Equal("bot", created.Username);
        Assert.Empty(created.UsedBy);
        Assert.DoesNotContain(Token, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, (await RowAsync(created.Id)).SecretCiphertext, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_SshKey_ReturnsFingerprint_NeverThePrivateKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var response = await PostAsync(ws, SshKeyRequest("deploy-key"));
        var body = await response.Content.ReadAsStringAsync(Ct);

        var created = await ApiAssert.Success<CredentialResponse>(response);
        Assert.Equal(ServerRequests.PrivateKeyFingerprint, created.KeyFingerprint);
        Assert.Null(created.Username);
        Assert.DoesNotContain("PRIVATE KEY", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_InvalidKey_ReturnsInvalidKey()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, new CreateCredentialRequest("bad", CredentialKind.SshKey, null, null, null, null, "not a key", null)),
            HttpStatusCode.BadRequest, CredentialErrors.Codes.InvalidKey);
    }

    [Fact]
    public async Task Create_TokenKindWithoutToken_ReturnsValidationFailed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, new CreateCredentialRequest("empty", CredentialKind.Token, null, null, null, null, null, null)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_DuplicateName_ReturnsNameTaken()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, TokenRequest("dup"));
        await ApiAssert.Error(await PostAsync(ws, UsernamePasswordRequest("dup")), HttpStatusCode.Conflict, CredentialErrors.Codes.NameTaken);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task List_HidesPrivateServerCredentials()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var token = await CreateAsync(ws, TokenRequest("github"));
        var login = await CreateAsync(ws, UsernamePasswordRequest("login"));
        // A server with a password typed in its own form (no name): a private credential, not part of the library.
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost()));

        var all = await ListAsync(ws);
        Assert.DoesNotContain(all, c => c.Id == server.Credential.Id);
        Assert.Contains(all, c => c.Id == token.Id);
        Assert.Contains(all, c => c.Id == login.Id);
        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, server.Credential.Id), Ct), HttpStatusCode.NotFound, CredentialErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_OtherWorkspace_ReturnsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(owner, TokenRequest("mine"));
        await ApiAssert.Error(await other.Client.GetAsync(ById(other, created.Id), Ct), HttpStatusCode.NotFound, CredentialErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_NullSecret_KeepsSecret_ChangesDetails()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, UsernamePasswordRequest("login"));
        var before = (await RowAsync(created.Id)).SecretCiphertext;

        var updated = await ApiAssert.Success<CredentialResponse>(await PutAsync(ws, created.Id,
            new UpdateCredentialRequest("ci login", "other-user", null, null, null, null)));

        Assert.Equal("ci login", updated.Description);
        Assert.Equal("other-user", updated.Username);
        Assert.Equal(before, (await RowAsync(created.Id)).SecretCiphertext);
    }

    [Fact]
    public async Task Update_NewToken_ReplacesSecret()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, TokenRequest("github"));
        var before = (await RowAsync(created.Id)).SecretCiphertext;

        await ApiAssert.Success<CredentialResponse>(await PutAsync(ws, created.Id,
            new UpdateCredentialRequest(null, null, null, "ghp_otherToken", null, null)));

        Assert.NotEqual(before, (await RowAsync(created.Id)).SecretCiphertext);
    }

    [Fact]
    public async Task Update_UsernamePasswordWithoutUsername_ReturnsUsernameRequired()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, UsernamePasswordRequest("login"));
        await ApiAssert.Error(await PutAsync(ws, created.Id, new UpdateCredentialRequest(null, null, null, null, null, null)),
            HttpStatusCode.BadRequest, CredentialErrors.Codes.UsernameRequired);
    }

    [Fact]
    public async Task WorkspaceKey_IsListed_ButReadOnly()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group + ServerEndpoints.SshKey), Ct); // creates the key

        var key = Assert.Single(await ListAsync(ws), c => c.IsWorkspaceKey);
        Assert.Equal(CredentialKind.SshKey, key.Kind);
        await ApiAssert.Error(await PutAsync(ws, key.Id, new UpdateCredentialRequest("x", null, null, null, null, null)),
            HttpStatusCode.Conflict, CredentialErrors.Codes.WorkspaceKey);
        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, key.Id), Ct), HttpStatusCode.Conflict, CredentialErrors.Codes.WorkspaceKey);
    }

    [Fact]
    public async Task Delete_Unused_NoContent()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, TokenRequest("old"));

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ById(ws, created.Id), Ct)).StatusCode);
        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, created.Id), Ct), HttpStatusCode.NotFound, CredentialErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Delete_UsedByRepository_ReturnsInUse_AndListsTheUser()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, TokenRequest("github"));
        var repository = await RepositoryAsync(ws, "charts", credential.Id);

        var listed = Assert.Single(await ListAsync(ws), c => c.Id == credential.Id);
        Assert.Equal([new CredentialUsageResponse(CredentialUsageType.SourceRepository, repository.Id, "charts")], listed.UsedBy);
        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, credential.Id), Ct), HttpStatusCode.Conflict, CredentialErrors.Codes.InUse);
    }

    [Fact]
    public async Task Server_PicksLibraryCredential_DeleteServerKeepsIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, SshKeyRequest("deploy-key"));

        var server = await ServerRequests.CreateAsync(ws,
            ServerRequests.Create(ServerRequests.NewHost(), auth: new SavedCredentialServerAuth(credential.Id)));

        Assert.Equal(credential.Id, server.Credential.Id);
        Assert.Equal(AuthMethod.SshKey, server.AuthMethod);
        var listed = Assert.Single(await ListAsync(ws), c => c.Id == credential.Id);
        Assert.Contains(listed.UsedBy, u => u.Type == CredentialUsageType.Server && u.Id == server.Id);
        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, credential.Id), Ct), HttpStatusCode.Conflict, CredentialErrors.Codes.InUse);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ServerRequests.ById(ws, server.Id), Ct)).StatusCode);
        // A library credential outlives the servers using it.
        await ApiAssert.Success<CredentialResponse>(await ws.Client.GetAsync(ById(ws, credential.Id), Ct));
    }

    [Fact]
    public async Task Server_TokenCredential_ReturnsKindNotSupported()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, TokenRequest("github"));
        await ApiAssert.Error(await ServerRequests.PostCreateAsync(ws,
                ServerRequests.Create(ServerRequests.NewHost(), auth: new SavedCredentialServerAuth(credential.Id))),
            HttpStatusCode.BadRequest, CredentialErrors.Codes.KindNotSupported);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Server_PrivateCredentialOfAnotherServer_ReturnsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var first = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost()));
        await ApiAssert.Error(await ServerRequests.PostCreateAsync(ws,
                ServerRequests.Create(ServerRequests.NewHost(), auth: new SavedCredentialServerAuth(first.Credential.Id))),
            HttpStatusCode.NotFound, CredentialErrors.Codes.NotFound);
    }

    /// <summary>A repository saved before the library: token on its own row (purpose source-token).</summary>
    private async Task<Guid> LegacyRepositoryAsync(TestWorkspace ws, string name, string token, string? username = null)
    {
        var repository = await RepositoryAsync(ws, name, null);
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var secrets = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        var row = await db.Set<SourceRepository>().SingleAsync(r => r.Id == repository.Id, Ct);
        var entry = db.Entry(row);
        entry.Property(nameof(SourceRepository.LegacyAuthType)).CurrentValue = SourceAuthType.Token;
        entry.Property(nameof(SourceRepository.LegacyUsername)).CurrentValue = username;
        entry.Property(nameof(SourceRepository.LegacyTokenCiphertext)).CurrentValue =
            secrets.Encrypt(token, new SecretScope(ws.Id, SecretPurposes.SourceToken));
        await db.SaveChangesAsync(Ct);
        return repository.Id;
    }

    private async Task MoveAsync()
    {
        using var scope = api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ICredentialMoveService>().MoveLegacyTokensAsync(Ct);
    }

    [Fact]
    public async Task Move_LegacyToken_BecomesNamedTokenCredential_Idempotent()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, TokenRequest("taken-token")); // forces the "-2" suffix
        var plain = await LegacyRepositoryAsync(ws, "plain", "ghp_legacyOne", "bot");
        var taken = await LegacyRepositoryAsync(ws, "taken", "ghp_legacyTwo");

        await MoveAsync();
        await MoveAsync();

        var library = (await ListAsync(ws)).Where(c => c.Kind == CredentialKind.Token).ToList();
        var moved = Assert.Single(library, c => c.Name == "plain-token");
        Assert.Equal("bot", moved.Username);
        Assert.Single(library, c => c.Name == "taken-token-2");
        Assert.Equal(3, library.Count); // the second move created nothing
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(
            await ws.Client.GetAsync(ws.Url($"{SourceRepositoryEndpoints.Group}/{plain}"), Ct));
        Assert.Equal(moved.Id, repository.CredentialId);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.Set<SourceRepository>().AsNoTracking().Where(r => r.Id == plain || r.Id == taken).ToListAsync(Ct);
        Assert.All(rows, r => Assert.Null(r.LegacyTokenCiphertext));
        // Re-encrypted for the credential purpose: the token decrypts there, the plaintext is not stored.
        var secret = (await RowAsync(moved.Id)).SecretCiphertext;
        Assert.DoesNotContain("ghp_legacyOne", secret, StringComparison.Ordinal);
        var json = scope.ServiceProvider.GetRequiredService<ISecretProtector>().Decrypt(secret, new SecretScope(ws.Id, SecretPurposes.Credential));
        Assert.Contains("ghp_legacyOne", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Move_UnreadableLegacyToken_IsDropped_AndTheRepositorySaysSo()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var id = await LegacyRepositoryAsync(ws, "broken", "ghp_lost");
        using (var scope = api.Services.CreateScope())
        {
            // As if the key ring changed since the token was saved.
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Set<SourceRepository>().SingleAsync(r => r.Id == id, Ct);
            db.Entry(row).Property(nameof(SourceRepository.LegacyTokenCiphertext)).CurrentValue = "dp1:not-a-ciphertext";
            await db.SaveChangesAsync(Ct);
        }

        await MoveAsync();

        var repository = await ApiAssert.Success<SourceRepositoryResponse>(
            await ws.Client.GetAsync(ws.Url($"{SourceRepositoryEndpoints.Group}/{id}"), Ct));
        Assert.Null(repository.CredentialId);
        Assert.False(repository.LastTestOk);
        Assert.Contains("pick a credential", repository.LastTestMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(await ListAsync(ws), c => c.Kind == CredentialKind.Token);
    }

    [Fact]
    public async Task Update_ServerSavedPasswordWithoutUsername_Allowed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        // "Save as reusable credential" in the server form: a named password with no username of its own.
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(), credentialName: "root-login"));

        var updated = await ApiAssert.Success<CredentialResponse>(await PutAsync(ws, server.Credential.Id,
            new UpdateCredentialRequest("prod root", null, null, null, null, null)));

        Assert.Equal("prod root", updated.Description);
        Assert.Null(updated.Username);
    }

    [Fact]
    public async Task RepositoryTest_UnreadableCredential_ReturnsOkFalse()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var credential = await CreateAsync(ws, TokenRequest("github"));
        var repository = await RepositoryAsync(ws, "unreadable", credential.Id);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Set<Credential>().SingleAsync(c => c.Id == credential.Id, Ct);
            db.Entry(row).Property(nameof(Credential.SecretCiphertext)).CurrentValue = "dp1:not-a-ciphertext";
            await db.SaveChangesAsync(Ct);
        }

        var result = await ApiAssert.Success<SourceTestResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{SourceRepositoryEndpoints.Group}/{repository.Id}/test"), new TestSourceRepositoryRequest(null), TestJson.Options, Ct));

        Assert.False(result.Ok);
        Assert.Contains("decrypted", result.Error!.Message, StringComparison.Ordinal);
    }
}
