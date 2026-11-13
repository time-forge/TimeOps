using TimeOps.Sources.Git;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class GitErrorClassifierTests
{
    [Theory]
    [InlineData("fatal: Authentication failed for 'https://h/r/'", SourceErrorKind.AuthenticationFailed)]
    [InlineData("fatal: could not read Username for 'https://h': terminal prompts disabled", SourceErrorKind.AuthenticationFailed)]
    [InlineData("fatal: unable to access 'https://h/r/': The requested URL returned error: 403", SourceErrorKind.AuthenticationFailed)]
    [InlineData("fatal: unable to access 'https://h/r/': The requested URL returned error: 401", SourceErrorKind.AuthenticationFailed)]
    [InlineData("remote: Repository not found.\nfatal: repository 'https://h/r/' not found", SourceErrorKind.RepositoryNotFound)]
    [InlineData("fatal: unable to access 'https://h/r/': The requested URL returned error: 404", SourceErrorKind.RepositoryNotFound)]
    [InlineData("fatal: '/tmp/x' does not appear to be a git repository", SourceErrorKind.RepositoryNotFound)]
    [InlineData("fatal: unable to access 'https://h/': Could not resolve host: h", SourceErrorKind.Unreachable)]
    [InlineData("fatal: unable to access 'https://h/': Failed to connect to h port 443 after 3 ms: Connection refused", SourceErrorKind.Unreachable)]
    [InlineData("fatal: unable to access 'https://h/': Operation timed out after 30001 milliseconds", SourceErrorKind.Unreachable)]
    [InlineData("boom", SourceErrorKind.Failed)]
    [InlineData("fatal: unable to access 'https://h/org/openssl/': The requested URL returned error: 500", SourceErrorKind.Failed)]
    [InlineData("error: Server does not allow request for unadvertised object in 'https://h/rustls-timed-out'", SourceErrorKind.Failed)]
    [InlineData("fatal: repository 'https://h/org/tls-tools/' not found", SourceErrorKind.RepositoryNotFound)]
    [InlineData("fatal: unable to access 'https://h/': SSL certificate problem: unable to get local issuer certificate", SourceErrorKind.Unreachable)]
    public void Classify(string stderr, SourceErrorKind expected) => Assert.Equal(expected, GitErrorClassifier.Classify(stderr));
}
