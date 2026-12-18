using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Injection;

/// <summary>
/// docs/security.md SEC-57: YAML nested deep enough to overflow the stack (the process dies, .NET cannot catch it), an
/// alias bomb (a few hundred bytes, gigabytes once expanded) and oversized or deeply nested JSON are refused with 400,
/// within the size every field already allows.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ParsingLimitsTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    /// <summary>Overflowed the stack of a request thread before the fix at 6 000 levels; 60 KB fits every 64 000-byte field.</summary>
    private const int CrashDepth = 30_000;
    private const string ConfigMap = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: x }\n";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Deep(int depth = CrashDepth) => new string('[', depth) + new string(']', depth);

    /// <summary>Seven levels of ten aliases: 493 bytes, 16 s and 8 GB in the manifest parser before the fix.</summary>
    private static string Bomb()
    {
        var yaml = new StringBuilder("l0: &l0 [\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\"]\n");
        for (var i = 1; i <= 7; i++) yaml.Append($"l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        return yaml.ToString();
    }

    private static string Indent(string yaml) =>
        string.Concat(yaml.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => "  " + line + "\n"));

    /// <summary>An alias inside its own anchor: YamlStream links it back, a cycle every walk follows until the stack overflows.</summary>
    private const string Cycle = "self: &a [ x, *a ]\n";

    /// <summary>The bomb written top down: every alias names an anchor defined after it.</summary>
    private static string BombTopDown()
    {
        var yaml = new StringBuilder("z:\n");
        for (var i = 7; i >= 1; i--) yaml.Append($"  l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        return yaml.Append("  l0: &l0 [\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\",\"lol\"]\n").ToString();
    }

    public static TheoryData<string> HostileManifests() => new()
    {
        ConfigMap + "data:\n  deep: " + Deep() + "\n",
        ConfigMap + "data:\n" + Indent(Bomb()),
        ConfigMap + "data:\n" + Indent(BombTopDown()),
        ConfigMap + "data:\n" + Indent(Cycle),
    };

    public static TheoryData<string> HostileValues() => new()
    {
        "deep: " + Deep() + "\n", Bomb(), BombTopDown(), "self: &a [ \"${{ secrets.A }}\", *a ]\n",
    };

    [Theory]
    [MemberData(nameof(HostileManifests))]
    public async Task CreateApp_YamlDeepOrAliasBomb_IsBadRequestOnYaml(string yaml)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, AppSecretReferenceTests.Yaml(clusterId, yaml)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("invalid YAML", Assert.Single(error.Details!["yaml"]), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(HostileValues))]
    public async Task CreateApp_ValuesDeepOrAliasBomb_IsBadRequestOnValues(string values)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, AppSecretReferenceTests.Chart(clusterId, values)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("not valid YAML", Assert.Single(error.Details!["valuesYaml"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateProfile_ModuleArgumentsNestedToCrashDepth_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var yaml = "apiVersion: timeops/v1\nkind: Profile\nmetadata: { name: t }\nspec:\n  steps:\n    - name: a\n      module:\n        file:\n          path: "
                   + Deep() + "\n";

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(ws.Url(ProfileEndpoints.Group), new CreateProfileRequest(yaml, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);
    }

    [Fact]
    public async Task Request_JsonNestedDeeperThanTheReader_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var body = "{\"yaml\":\"x\",\"extra\":" + Deep(1_000) + "}";

        await ApiAssert.Error(await ws.Client.PostAsync(ws.Url(ProfileEndpoints.Group), new StringContent(body, Encoding.UTF8, "application/json"), Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.BadRequest);
    }

    [Fact]
    public void Kestrel_RequestBodies_AreLimitedToOneMebibyte()
    {
        // The test host is not Kestrel: the limit is checked as configured, Kestrel enforces it (413, the upload raises its own).
        var kestrel = api.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        Assert.Equal(RequestLimitsConfig.MaxRequestBodyBytes, kestrel.Limits.MaxRequestBodySize);
        Assert.Equal(1024L * 1024, RequestLimitsConfig.MaxRequestBodyBytes);
    }
}
