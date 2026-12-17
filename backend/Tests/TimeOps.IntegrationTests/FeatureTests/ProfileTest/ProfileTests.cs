using TimeOps.Domains.Repositories;
using TimeOps.Domains.Entities;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ProfileTest;

public sealed class ProfileTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Yaml(string name, string step = "echo hi") => $$"""
        apiVersion: timeops/v1
        kind: Profile
        metadata: { name: {{name}}, description: test profile }
        spec:
          inputs:
            token: { sensitive: true }
          steps:
            - name: Say
              module:
                shell: { cmd: "{{step}}" }
        """;

    private static string Url(TestWorkspace ws, string path = "") => ws.Url(ProfileEndpoints.Group + path);

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, string yaml, string? template = null) =>
        ws.Client.PostAsJsonAsync(Url(ws), new CreateProfileRequest(yaml, template), TestJson.Options, Ct);

    private static async Task<WorkspaceProfileDetailResponse> CreateAsync(TestWorkspace ws, string yaml, string? template = null) =>
        await ApiAssert.Success<WorkspaceProfileDetailResponse>(await PostAsync(ws, yaml, template));

    [Fact]
    public async Task Create_FromTemplateYaml_ThenGetAndList()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var template = await ApiAssert.Success<ProfileTemplateResponse>(
            await ws.Client.GetAsync(ApiRoutes.Prefix + ProfileTemplateEndpoints.Group + "/hello", Ct));

        var created = await CreateAsync(ws, template.Yaml, "hello");
        var fetched = await ApiAssert.Success<WorkspaceProfileDetailResponse>(await ws.Client.GetAsync(Url(ws, $"/{created.Profile.Id}"), Ct));
        var list = await ApiAssert.Success<List<WorkspaceProfileResponse>>(await ws.Client.GetAsync(Url(ws), Ct));

        Assert.Equal("hello", fetched.Profile.Name);
        Assert.Equal("hello", fetched.Profile.SourceTemplate);
        Assert.Equal(template.Yaml, fetched.Yaml);
        Assert.Equal(4, fetched.Steps.Count);
        Assert.Single(list, p => p.Id == created.Profile.Id);
    }

    [Fact]
    public async Task Create_InvalidYaml_IsAFieldError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await PostAsync(ws, "apiVersion: nope"), HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);

        Assert.True(error.Details!.ContainsKey(ProfileErrors.YamlField));
    }

    [Fact]
    public async Task Create_TooLargeYaml_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PostAsync(ws, Yaml("big") + "\n#" + new string('x', 64_001)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_DuplicateName_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Yaml("dup"));

        await ApiAssert.Error(await PostAsync(ws, Yaml("dup")), HttpStatusCode.Conflict, ProfileErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task Update_ChangesYamlAndName()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Yaml("before"));

        var updated = await ApiAssert.Success<WorkspaceProfileDetailResponse>(await ws.Client.PutAsJsonAsync(Url(ws, $"/{created.Profile.Id}"),
            new UpdateProfileRequest(Yaml("after", "echo changed")), TestJson.Options, Ct));

        Assert.Equal("after", updated.Profile.Name);
        Assert.Contains("echo changed", updated.Yaml, StringComparison.Ordinal);
        Assert.NotNull(updated.Profile.UpdatedAt);
    }

    [Fact]
    public async Task Update_RenameToExistingName_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Yaml("taken"));
        var other = await CreateAsync(ws, Yaml("other"));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Url(ws, $"/{other.Profile.Id}"), new UpdateProfileRequest(Yaml("taken")),
            TestJson.Options, Ct), HttpStatusCode.Conflict, ProfileErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task Delete_ThenGet_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Yaml("gone"));

        var deleted = await ws.Client.DeleteAsync(Url(ws, $"/{created.Profile.Id}"), Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, $"/{created.Profile.Id}"), Ct), HttpStatusCode.NotFound, ProfileErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_CannotSeeOrChange()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(owner, Yaml("mine"));
        var url = Url(other, $"/{created.Profile.Id}");

        await ApiAssert.Error(await other.Client.GetAsync(url, Ct), HttpStatusCode.NotFound, ProfileErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.PutAsJsonAsync(url, new UpdateProfileRequest(Yaml("x")), TestJson.Options, Ct),
            HttpStatusCode.NotFound, ProfileErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.DeleteAsync(url, Ct), HttpStatusCode.NotFound, ProfileErrors.Codes.NotFound);
        Assert.Empty(await ApiAssert.Success<List<WorkspaceProfileResponse>>(await other.Client.GetAsync(Url(other), Ct)));
    }

    [Fact]
    public async Task Validate_Ok_ReturnsNameInputsAndSteps()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await ApiAssert.Success<ProfileValidationResponse>(await ws.Client.PostAsJsonAsync(Url(ws, ProfileEndpoints.Validate),
            new ValidateProfileRequest(Yaml("ok")), TestJson.Options, Ct));

        Assert.True(result.Valid);
        Assert.Equal("ok", result.Name);
        Assert.Contains(result.Inputs, i => i.Name == "token" && i.Sensitive && i.Default is null);
        Assert.Equal(["Say"], result.Steps);
    }

    [Fact]
    public async Task Validate_SyntaxError_ReturnsLine()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await ApiAssert.Success<ProfileValidationResponse>(await ws.Client.PostAsJsonAsync(Url(ws, ProfileEndpoints.Validate),
            new ValidateProfileRequest("apiVersion: timeops/v1\nkind: Profile\nmetadata: { name: t }\nspec:\n  steps:\n   - name: a\n  run: x\n"),
            TestJson.Options, Ct));

        Assert.False(result.Valid);
        Assert.NotNull(result.Line);
        Assert.NotNull(result.Error);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Validate_SensitiveDefault_IsInvalid()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var result = await ApiAssert.Success<ProfileValidationResponse>(await ws.Client.PostAsJsonAsync(Url(ws, ProfileEndpoints.Validate),
            new ValidateProfileRequest(Yaml("s").Replace("{ sensitive: true }", "{ sensitive: true, default: abc }", StringComparison.Ordinal)),
            TestJson.Options, Ct));

        Assert.False(result.Valid);
        Assert.Contains("default", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_NameLongerThan100_IsAFieldErrorNot500()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PostAsync(ws, Yaml(new string('n', 101))), HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);
    }

    [Fact]
    public async Task StoredProfileTheParserNowRejects_StillListsAndOpens()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        // Saved before a stricter parser: a sensitive input with a default (rejected since profiles hold no secrets).
        var legacy = Yaml("legacy").Replace("{ sensitive: true }", "{ sensitive: true, default: abc }", StringComparison.Ordinal);
        Guid id;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IProfileRepository>();
            var entity = new ProvisionProfile(ws.Id, "legacy", "old", legacy, "0123456789abcdef", null, DateTime.UtcNow);
            await repo.AddAsync(entity, Ct);
            await repo.SaveChangesAsync(Ct);
            id = entity.Id;
        }

        var list = await ApiAssert.Success<List<WorkspaceProfileResponse>>(await ws.Client.GetAsync(Url(ws), Ct));
        var detail = await ApiAssert.Success<WorkspaceProfileDetailResponse>(await ws.Client.GetAsync(Url(ws, $"/{id}"), Ct));

        Assert.NotNull(Assert.Single(list).ParseError);
        Assert.Equal(legacy, detail.Yaml);
        Assert.NotNull(detail.Profile.ParseError);
    }

    [Fact]
    public async Task Repository_DuplicateNameRace_IsReportedNotThrown()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await using var scope = api.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IProfileRepository>();
        await repo.AddAsync(new ProvisionProfile(ws.Id, "same", "", Yaml("same"), "a", null, DateTime.UtcNow), Ct);
        await repo.AddAsync(new ProvisionProfile(ws.Id, "same", "", Yaml("same"), "b", null, DateTime.UtcNow), Ct);

        Assert.False(await repo.TrySaveChangesAsync(Ct));
    }
}
