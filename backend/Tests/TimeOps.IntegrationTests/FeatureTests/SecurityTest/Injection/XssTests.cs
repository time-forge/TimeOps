using System.Net;
using System.Net.Http.Json;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Contracts.Profiles;
using TimeOps.Contracts.Clusters;
using TimeOps.Contracts.Credentials;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Contracts.Secrets;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Contracts.Servers;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Injection;

/// <summary>
/// docs/security.md SEC-54: text from a request that the UI shows later. Markup is stored and returned as plain text in JSON
/// (React escapes it when it renders); names and descriptions refuse control characters and the bidirectional overrides
/// that make a value read differently from what it is (<c>U+202E</c>: <c>"invoice\u202Efdp.exe"</c> shows as
/// <c>invoiceexe.pdf</c>); honest text (Vietnamese, right-to-left scripts, emoji with joiners) is kept. API responses are
/// never sniffed as another type nor cached by the browser.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class XssTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private const string NoSniff = "nosniff";
    private const string NoStore = "no-store";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Each one a different way to make a name lie or break a terminal: overrides, isolates, C0, DEL, C1, ANSI escape.</summary>
    public static TheoryData<string> HostileText =>
    [
        "invoice\u202Efdp.exe",   // RIGHT-TO-LEFT OVERRIDE
        "invoice\u202Dexe.pdf",   // LEFT-TO-RIGHT OVERRIDE
        "a\u202Ab",               // LEFT-TO-RIGHT EMBEDDING
        "a\u2067b\u2069",         // RIGHT-TO-LEFT ISOLATE ... POP DIRECTIONAL ISOLATE
        "a\0b",                   // NUL
        "red\u001B[31mtext",      // ANSI escape (logs, terminals)
        "a\u007Fb",               // DEL
        "a\u0085b",               // NEXT LINE (C1)
        "two\nlines",             // a name is one line
    ];

    /// <summary>Text the rule must keep: diacritics, right-to-left scripts (their own direction, no override), emoji joined by ZWJ.</summary>
    public static TheoryData<string> HonestText =>
    [
        "Máy chủ Hà Nội",
        "خادم الإنتاج",
        "שרת ראשי",
        "👩\u200D💻 team",
        "prod (eu-west) #1",
    ];

    [Theory]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\"><svg onload=alert(1)>")]
    [InlineData("javascript:alert(1)")]
    public async Task Create_NameWithMarkup_IsReturnedAsJsonText(string name)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var response = await PostCreateAsync(ws, Create(NewHost(), name: name));

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(name, (await ApiAssert.Success<ServerDetailResponse>(response)).Name);
    }

    [Theory]
    [MemberData(nameof(HostileText))]
    public async Task CreateServer_NameWithControlOrBidiCharacter_IsRefused(string name)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await PostCreateAsync(ws, Create(NewHost(), name: name)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.Contains("name", error.Details!.Keys);
    }

    [Theory]
    [MemberData(nameof(HostileText))]
    public async Task CreateCredential_NameOrDescriptionWithControlOrBidiCharacter_IsRefused(string text)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var name = await ApiAssert.Error(await CredentialRequests.PostAsync(ws, CredentialRequests.TokenRequest(text)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Contains("name", name.Details!.Keys);
        if (text.Contains('\n')) return; // a description may have several lines
        var description = await ApiAssert.Error(await CredentialRequests.PostAsync(ws,
                CredentialRequests.TokenRequest("token") with { Description = text }),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Contains("description", description.Details!.Keys);
    }

    [Theory]
    [MemberData(nameof(HostileText))]
    public async Task CreateWorkspace_NameOrDescriptionWithControlOrBidiCharacter_IsRefused(string text)
    {
        var client = await api.CreateSignedInClientAsync();

        var name = await ApiAssert.Error(await client.PostAsJsonAsync(TestWorkspace.Route, new CreateWorkspaceRequest(text, null, null), Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Contains("name", name.Details!.Keys);
        if (text.Contains('\n')) return;
        var description = await ApiAssert.Error(await client.PostAsJsonAsync(TestWorkspace.Route,
                new CreateWorkspaceRequest("Team " + Guid.NewGuid().ToString("N")[..8], null, text), Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Contains("description", description.Details!.Keys);
    }

    /// <summary>The other free-text fields of the spec's table: each refuses an override, an isolate, a NUL and an escape (validation runs first).</summary>
    public static TheoryData<string, string, string> OtherFields()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var bad in new[] { "invoice\u202Efdp.exe", "a\u2067b\u2069", "a\0b", "red\u001B[31mtext" })
        foreach (var (request, field) in new[]
                 {
                     ("cluster-from-server", "name"), ("cluster-import", "name"), ("secret", "description"), ("variable-group", "description"),
                     ("source-repository", "description"), ("docker-host", "name"), ("access-token", "name"), ("environment-name", "name"),
                     ("environment-description", "description"),
                 })
            data.Add(request, field, bad);
        return data;
    }

    [Theory]
    [MemberData(nameof(OtherFields))]
    public async Task Create_OtherFreeTextFieldWithControlOrBidiCharacter_IsRefused(string request, string field, string bad)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        (string Url, object Body) call = request switch
        {
            "cluster-from-server" => (ws.Url(ClusterEndpoints.Group + ClusterEndpoints.FromServer), new CreateClusterFromServerRequest(Guid.NewGuid(), bad)),
            "cluster-import" => (ws.Url(ClusterEndpoints.Group + ClusterEndpoints.Import), new ImportClusterRequest(bad, "apiVersion: v1", null, null)),
            "secret" => (ws.Url(SecretEndpoints.Group), new CreateSecretRequest("DB_PASS", "value", bad)),
            "variable-group" => (ws.Url(VariableGroupEndpoints.Group), new CreateVariableGroupRequest("prod", bad, null)),
            "source-repository" => (ws.Url(SourceRepositoryEndpoints.Group), new CreateSourceRepositoryRequest("repo", "https://example.com/r.git", bad, null)),
            "docker-host" => (ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(Guid.NewGuid(), bad)),
            "access-token" => (ApiRoutes.Prefix + ApiTokenEndpoints.MineGroup, new CreateApiTokenRequest(bad, [ApiTokenScopes.McpRead], true, [], 30)),
            "environment-name" => (ws.Url(EnvironmentEndpoints.Group), new CreateEnvironmentRequest(bad, null, null, false, null)),
            "environment-description" => (ws.Url(EnvironmentEndpoints.Group), new CreateEnvironmentRequest("prod", bad, null, false, null)),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };

        var error = await ApiAssert.Error(await ws.Client.PostAsync(call.Url, JsonContent.Create(call.Body, call.Body.GetType(), options: TestJson.Options), Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey(field), $"{request}: {string.Join(", ", error.Details.Keys)}");
    }

    /// <summary>A rename goes through the rule too: an honest record cannot be given a lying name afterwards.</summary>
    [Theory]
    [InlineData("invoice\u202Efdp.exe")]
    [InlineData("a\0b")]
    public async Task Update_NameOrDescriptionWithControlOrBidiCharacter_IsRefused(string bad)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost(), name: "web"));
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest("token"));

        async Task RefusedAsync(HttpResponseMessage response, string field) =>
            Assert.Contains(field, (await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed)).Details!.Keys);

        await RefusedAsync(await ws.Client.PutAsJsonAsync(ById(ws, server.Id),
            new UpdateServerRequest(bad, server.Host, server.Port, server.Username, null, ""), Ct), "name");
        await RefusedAsync(await ws.Client.PutAsJsonAsync(ws.Self, new UpdateWorkspaceRequest(bad, ws.Workspace.Slug, null), Ct), "name");
        await RefusedAsync(await ws.Client.PutAsJsonAsync(ws.Self, new UpdateWorkspaceRequest(ws.Workspace.Name, ws.Workspace.Slug, bad), Ct), "description");
        await RefusedAsync(await ws.Client.PutAsJsonAsync(CredentialRequests.ById(ws, credential.Id),
            new UpdateCredentialRequest(bad, null, null, null, null, null), Ct), "description");
        await RefusedAsync(await PostCreateAsync(ws, Create(NewHost(), name: "db", credentialName: bad)), "credentialName");
    }

    /// <summary>
    /// A profile's name, description and step names come from its YAML, where a double-quoted scalar turns <c>\u202E</c> or
    /// <c>\0</c> into the character itself (the escapes below are YAML's, not C#'s: raw string).
    /// </summary>
    [Theory]
    [InlineData("name", "base\\u202Eexe.sh", "d", "Say")]
    [InlineData("name", "base\\u200B", "d", "Say")]
    [InlineData("name", "a\\0b", "d", "Say")]
    [InlineData("description", "base", "a\\u2067b", "Say")]
    [InlineData("step", "base", "d", "Say\\u202Eyas")]
    public async Task Profile_TextWithControlOrInvisibleCharacter_IsRefused(string where, string name, string description, string step)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var yaml = $$"""
            apiVersion: timeops/v1
            kind: Profile
            metadata: { name: "{{name}}", description: "{{description}}" }
            spec:
              steps:
                - name: "{{step}}"
                  module:
                    shell: { cmd: "echo hi" }
            """;

        var error = await ApiAssert.Error(await ws.Client.PostAsJsonAsync(ws.Url(ProfileEndpoints.Group), new CreateProfileRequest(yaml, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);
        Assert.Contains(where, error.Message, StringComparison.OrdinalIgnoreCase);
        var validated = await ApiAssert.Success<ProfileValidationResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url(ProfileEndpoints.Group + ProfileEndpoints.Validate), new ValidateProfileRequest(yaml), TestJson.Options, Ct));
        Assert.False(validated.Valid);
    }

    [Theory]
    [MemberData(nameof(HonestText))]
    public async Task Create_HonestTextInEveryScript_IsKept(string text)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        Assert.Equal(text, (await CreateAsync(ws, Create(NewHost(), name: text))).Name);
        var credential = await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest(text) with { Description = text + "\nsecond line" });
        Assert.Equal((text, text + "\nsecond line"), (credential.Name, credential.Description));
    }

    [Fact]
    public async Task ApiResponses_AreNeverSniffedNorCached()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        foreach (var response in new[]
                 {
                     await ws.Client.GetAsync(ws.Url(ServerEndpoints.Group), Ct),                // data
                     await ws.Client.GetAsync(ApiRoutes.Prefix + "/does-not-exist", Ct),         // an error envelope
                     await api.CreateClient().GetAsync(ws.Url(ServerEndpoints.Group), Ct),       // 401, before any endpoint
                     await ws.Client.PostAsync(RunsHub.Route + "/negotiate?negotiateVersion=1", null, Ct), // a hub
                     await api.CreateClient().PostAsync(McpSetup.Route, null, Ct),               // MCP
                 })
        {
            Assert.Equal(NoSniff, string.Join(",", response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Contains(NoStore, response.Headers.CacheControl?.ToString() ?? "", StringComparison.Ordinal);
        }
    }
}
