using TimeOps.Sources.Git;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class LsRemoteParserTests
{
    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static readonly string C = new('c', 40);

    private static readonly string Output =
        $"ref: refs/heads/main\tHEAD\n{A}\tHEAD\n{A}\trefs/heads/main\n{B}\trefs/heads/dev\n{C}\trefs/tags/v2\n{B}\trefs/tags/v2^{{}}\n";

    [Fact]
    public void Match_Head_UsesSymref() => Assert.Equal(new ResolvedRevision(A, "refs/heads/main"), LsRemoteParser.Match(Output, "HEAD"));

    [Fact]
    public void Match_HeadWithoutSymref_RefNull() =>
        Assert.Equal(new ResolvedRevision(A, null), LsRemoteParser.Match($"{A}\tHEAD\n", "HEAD"));

    [Fact]
    public void Match_AnnotatedTag_Peeled() => Assert.Equal(new ResolvedRevision(B, "refs/tags/v2"), LsRemoteParser.Match(Output, "v2"));

    [Fact]
    public void Match_Branch() => Assert.Equal(new ResolvedRevision(B, "refs/heads/dev"), LsRemoteParser.Match(Output, "dev"));

    [Fact]
    public void Match_Missing_Null() => Assert.Null(LsRemoteParser.Match(Output, "nope"));

    [Fact]
    public void Match_Empty_Null() => Assert.Null(LsRemoteParser.Match("", "HEAD"));

    [Fact]
    public void Match_BranchAndTag_ThrowsAmbiguous() =>
        Assert.Equal(SourceErrorKind.AmbiguousRevision, Assert.Throws<SourceException>(() =>
            LsRemoteParser.Match($"{A}\trefs/heads/x\n{B}\trefs/tags/x\n", "x")).Kind);
}
