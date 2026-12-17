using TimeOps.Builds.Tests.Support;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Builds.Tests;

public sealed class BuildRequestValidatorTests : IDisposable
{
    private readonly TempContext _context = new TempContext().Write("Dockerfile", TempContext.SimpleDockerfile).Write("docker/api.Dockerfile", "FROM x\n");

    private BuildRequest Valid(string tag = "shop/web:1.0") => new(_context.Path, tag);

    [Theory]
    [InlineData("web")]
    [InlineData("web:latest")]
    [InlineData("shop/web:1.0.3-rc_1")]
    [InlineData("ghcr.io/acme/shop-web:abc123")]
    [InlineData("registry.example.com:5000/team/app")]
    [InlineData("localhost:5000/app:dev")]
    public void Validate_WithValidTag_Passes(string tag) => BuildRequestValidator.Validate(Valid(tag));

    [Theory]
    [InlineData("")]
    [InlineData("Web")]
    [InlineData("web:")]
    [InlineData("-web")]
    [InlineData("web;rm -rf /")]
    [InlineData("web@sha256:abc")]
    [InlineData("web:$(id)")]
    [InlineData("--push")]
    [InlineData("web\n")]
    [InlineData("`id`")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_WithInvalidTag_ThrowsInvalidRequest(string tag) => AssertInvalid(Valid(tag));

    [Fact]
    public void Validate_WithMissingContext_ThrowsInvalidRequest() =>
        AssertInvalid(new BuildRequest(Path.Combine(_context.Path, "missing"), "web"));

    [Theory]
    [InlineData("../Dockerfile")]
    [InlineData("/etc/Dockerfile")]
    [InlineData("docker/../Dockerfile")]
    [InlineData("./Dockerfile")]
    [InlineData("docker\\api.Dockerfile")]
    [InlineData("")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_WithDockerfileOutsideContext_ThrowsInvalidRequest(string path) => AssertInvalid(Valid() with { DockerfilePath = path });

    [Fact]
    public void Validate_WithDockerfileInSubdirectory_Passes() => BuildRequestValidator.Validate(Valid() with { DockerfilePath = "docker/api.Dockerfile" });

    [Fact]
    public void Validate_WithMissingDockerfile_ThrowsInvalidRequest() => AssertInvalid(Valid() with { DockerfilePath = "Other.Dockerfile" });

    [Theory]
    [InlineData("-x")]
    [InlineData("build stage")]
    [InlineData("--output=type=local")]
    [InlineData("x;id")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("x\n")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_WithInvalidTarget_ThrowsInvalidRequest(string target) => AssertInvalid(Valid() with { Target = target });

    [Fact]
    public void Validate_WithLabels_Passes() => BuildRequestValidator.Validate(Valid() with
    {
        Labels = new Dictionary<string, string> { ["io.timeops.build"] = "0199a", ["org.opencontainers.image.revision"] = "abc", ["x"] = "" },
    });

    [Theory]
    [InlineData("IO.timeops.build", "v")]
    [InlineData("-label", "v")]
    [InlineData("label.", "v")]
    [InlineData("a b", "v")]
    [InlineData("a=b", "v")]
    [InlineData("io.timeops.build", "one\ntwo")]
    public void Validate_WithInvalidLabel_ThrowsInvalidRequest(string key, string value) =>
        AssertInvalid(Valid() with { Labels = new Dictionary<string, string> { [key] = value } });

    [Fact]
    public void Validate_WithTooManyLabels_ThrowsInvalidRequest() =>
        AssertInvalid(Valid() with { Labels = Enumerable.Range(0, BuildRequestValidator.MaxEntries + 1).ToDictionary(i => $"l{i}", _ => "v") });

    [Theory]
    [InlineData("linux/amd64,linux/arm64")]
    [InlineData("linux")]
    [InlineData("linux/amd64 --push")]
    public void Validate_WithInvalidPlatform_ThrowsInvalidRequest(string platform) => AssertInvalid(Valid() with { Platform = platform });

    [Fact]
    public void Validate_WithPlatformAndTarget_Passes() =>
        BuildRequestValidator.Validate(Valid() with { Platform = "linux/arm64/v8", Target = "runtime" });

    [Theory]
    [InlineData("1ABC")]
    [InlineData("A-B")]
    [InlineData("A B")]
    [InlineData("A\n")]
    [InlineData("")]
    public void Validate_WithInvalidBuildArgName_ThrowsInvalidRequest(string name) =>
        AssertInvalid(Valid() with { BuildArgs = new Dictionary<string, string> { [name] = "v" } });

    [Theory]
    [InlineData("id,src=/etc/shadow")]
    [InlineData("a b")]
    [InlineData("id\n")]
    [InlineData("")]
    public void Validate_WithInvalidSecretId_ThrowsInvalidRequest(string id) =>
        AssertInvalid(Valid() with { Secrets = new Dictionary<string, string> { [id] = "v" } });

    [Fact]
    public void Validate_WithRegistryAndLoad_ThrowsInvalidRequest() =>
        AssertInvalid(Valid() with { Registry = new RegistryLogin("ghcr.io", "u", "p") });

    [Theory]
    [InlineData("ghcr.io/x", "u", "p")]
    [InlineData("ghcr.io", "", "p")]
    [InlineData("ghcr.io", "u", "p\nq")]
    [InlineData("ghcr.io", "us:er", "p")]
    [InlineData("ghcr.io\n", "u", "p")]
    public void Validate_WithInvalidRegistryLogin_ThrowsInvalidRequest(string server, string user, string password) =>
        AssertInvalid(Valid("ghcr.io/acme/web") with { Output = BuildOutput.Push, Registry = new RegistryLogin(server, user, password) });

    [Theory]
    [InlineData("runtime\n")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_WithTrailingLineBreakInTarget_ThrowsInvalidRequest(string target) => AssertInvalid(Valid() with { Target = target });

    [Fact]
    public void Validate_WithTooManyEntries_ThrowsInvalidRequest()
    {
        var many = Enumerable.Range(0, BuildRequestValidator.MaxEntries + 1).ToDictionary(i => "A" + i, _ => "v");
        AssertInvalid(Valid() with { BuildArgs = many });
        AssertInvalid(Valid() with { Secrets = many });
    }

    [Fact]
    public void Validate_WithNonPositiveLimits_ThrowsInvalidRequest()
    {
        AssertInvalid(Valid() with { Timeout = TimeSpan.Zero });
        AssertInvalid(Valid() with { MaxContextBytes = 0 });
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ToString_OfRegistryLogin_DoesNotShowPassword() =>
        Assert.DoesNotContain("s3cret", new RegistryLogin("ghcr.io", "u", "s3cret").ToString(), StringComparison.Ordinal);

    private static void AssertInvalid(BuildRequest request)
    {
        var e = Assert.Throws<BuildException>(() => BuildRequestValidator.Validate(request));
        Assert.Equal(BuildFailure.InvalidRequest, e.Failure);
    }

    public void Dispose() => _context.Dispose();
}
