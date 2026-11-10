using System.Net;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ProfileTest;

public sealed class ProfileTemplateTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Url = ApiRoutes.Prefix + ProfileTemplateEndpoints.Group;

    [Fact]
    public async Task List_ReturnsBuiltInsSortedByName()
    {
        var client = await api.CreateSignedInClientAsync();

        var templates = await ApiAssert.Success<List<ProfileSummaryResponse>>(await client.GetAsync(Url, Ct));

        Assert.Contains(templates, t => t.Name == "hello" && t.StepCount == 4);
        Assert.Contains(templates, t => t.Name == "k3s-uninstall");
        Assert.Equal(templates.Select(t => t.Name).Order(StringComparer.Ordinal), templates.Select(t => t.Name));
    }

    [Fact]
    public async Task List_Search_FiltersByNameOrDescription()
    {
        var client = await api.CreateSignedInClientAsync();

        var templates = await ApiAssert.Success<List<ProfileSummaryResponse>>(await client.GetAsync(Url + "?search=K3S", Ct));

        Assert.NotEmpty(templates);
        Assert.All(templates, t => Assert.Contains("k3s", t.Name + t.Description, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(templates, t => t.Name == "hello");
    }

    [Fact]
    public async Task Get_ReturnsYamlAndInputs()
    {
        var client = await api.CreateSignedInClientAsync();

        var template = await ApiAssert.Success<ProfileTemplateResponse>(await client.GetAsync(Url + "/hello", Ct));

        Assert.Contains("kind: Profile", template.Yaml, StringComparison.Ordinal);
        Assert.Contains(template.Inputs, i => i.Name == "message" && i.Default == "hello from TimeOps");
        Assert.Equal(4, template.Steps.Count);
    }

    [Fact]
    public async Task Get_Unknown_IsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.GetAsync(Url + "/nope", Ct), HttpStatusCode.NotFound, ProfileErrors.Codes.TemplateNotFound);
    }
}
