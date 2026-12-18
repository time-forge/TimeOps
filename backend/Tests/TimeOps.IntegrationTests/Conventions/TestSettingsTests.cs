using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.Conventions;

/// <summary>
/// The test Api reads no settings file of the developer's machine (<c>appsettings.json</c>, <c>appsettings.Development.json</c>
/// next to the Api, git-ignored): a test that passes only with them fails on CI.
/// </summary>
public sealed class TestSettingsTests
{
    [Fact]
    public async Task TestApi_ReadsNoSettingsFileOfTheApi()
    {
        await using var api = new TimeOpsApiFactory();

        var configuration = (IConfigurationRoot)api.Services.GetRequiredService<IConfiguration>();

        Assert.Empty(configuration.Providers.OfType<JsonConfigurationProvider>().Select(p => p.Source.Path));
    }
}
