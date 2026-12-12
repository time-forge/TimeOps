using TimeOps.Builds.Tests.Support;
using Xunit;

namespace TimeOps.Builds.Tests;

/// <summary>
/// Builds any directory of your own with the engine on this machine's Docker, to try it by hand. Opt-in: set
/// <c>TIMEOPS_BUILDS_TRY_CONTEXT</c> to the directory (with its Dockerfile). Optional: <c>TIMEOPS_BUILDS_TRY_TAG</c>
/// (default <c>timeops-try:latest</c>), <c>TIMEOPS_BUILDS_TRY_DOCKERFILE</c> (relative to the directory),
/// <c>TIMEOPS_BUILDS_TRY_NO_CACHE=1</c>. The image is kept, so you can <c>docker run</c> it afterwards.
/// </summary>
public sealed class TryBuildTests
{
    public const string ContextVariable = "TIMEOPS_BUILDS_TRY_CONTEXT";
    public const string TagVariable = "TIMEOPS_BUILDS_TRY_TAG";
    public const string DockerfileVariable = "TIMEOPS_BUILDS_TRY_DOCKERFILE";
    public const string NoCacheVariable = "TIMEOPS_BUILDS_TRY_NO_CACHE";
    private const string DefaultTag = "timeops-try:latest";

    [Fact]
    public async Task Build_OwnDirectory_OnRealDocker_LoadsTheImage()
    {
        var context = Environment.GetEnvironmentVariable(ContextVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(context), $"Set {ContextVariable}=<directory with a Dockerfile> to try a build.");
        var output = TestContext.Current.TestOutputHelper;
        var request = new BuildRequest(context!, Environment.GetEnvironmentVariable(TagVariable) ?? DefaultTag)
        {
            DockerfilePath = Environment.GetEnvironmentVariable(DockerfileVariable) ?? BuildRequest.DefaultDockerfile,
            NoCache = Environment.GetEnvironmentVariable(NoCacheVariable) == "1",
        };

        var result = await new ImageBuilder(new LocalBuildShell(new Dictionary<string, string>()))
            .BuildAsync(request, line => output?.WriteLine(line.Text), TestContext.Current.CancellationToken);

        output?.WriteLine($"image {request.ImageTag} = {result.ImageId} ({result.ContextBytes} bytes of context, {result.Duration})");
        Assert.StartsWith("sha256:", result.ImageId, StringComparison.Ordinal);
    }
}
