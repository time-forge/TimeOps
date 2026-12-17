using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.ServerFiles;
using TimeOps.Infra.Services.ServerFiles;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ServerFileTest;

/// <summary>The session store on its own: who gets a session and when it is closed.</summary>
public sealed class ServerFileSessionsTests
{
    private const int Max = 2;
    private readonly InMemoryServerFileSessions _sessions = new(TimeProvider.System);

    private static ServerFileSessionKey Key(Guid? user = null) => new(user ?? Guid.NewGuid(), Guid.Empty, Guid.Empty, null);

    private static FakeSftpSession Session() => new("host", new());

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task AnotherUserOrConnection_NeverGetsTheSession()
    {
        var key = Key();
        await using var lease = await _sessions.AddAsync(key, Session(), Max);

        Assert.Null(_sessions.Find(key with { UserId = Guid.NewGuid() }));
        Assert.Null(_sessions.Find(key with { ServerId = Guid.NewGuid() }));
        Assert.Null(_sessions.Find(key with { ConnectionVersion = Guid.NewGuid() }));
        await using var same = _sessions.Find(key);
        Assert.Same(lease!.Session, same!.Session);
    }

    [Fact]
    public async Task TwoRequestsConnecting_KeepOneSession()
    {
        var key = Key();
        var (first, second) = (Session(), Session());
        await using var a = await _sessions.AddAsync(key, first, Max);
        await using var b = await _sessions.AddAsync(key, second, Max);

        Assert.Same(first, b!.Session);
        Assert.True(second.Disposed);
    }

    [Fact]
    public async Task Full_ClosesTheUnusedOne_NeverOneInUse()
    {
        var (used, unused) = (Session(), Session());
        await using var lease = await _sessions.AddAsync(Key(), used, Max);
        await (await _sessions.AddAsync(Key(), unused, Max))!.DisposeAsync();

        await using var third = await _sessions.AddAsync(Key(), Session(), Max);
        Assert.NotNull(third);
        Assert.Equal((false, true), (used.Disposed, unused.Disposed));

        var refused = Session();
        Assert.Null(await _sessions.AddAsync(Key(), refused, Max));
        Assert.True(refused.Disposed);
    }

    [Fact]
    public async Task InUse_IsNotIdle_AndADiscardedOneClosesWithItsLastUser()
    {
        var key = Key();
        var session = Session();
        var first = (await _sessions.AddAsync(key, session, Max))!;
        var second = _sessions.Find(key)!;
        Assert.Equal(0, await _sessions.CloseIdleAsync(DateTime.MaxValue));

        first.Discard();
        Assert.Null(_sessions.Find(key));
        await first.DisposeAsync();
        Assert.False(session.Disposed);
        await second.DisposeAsync();
        Assert.True(session.Disposed);
    }

    [Fact]
    public void Transfers_AreLimited_AndGiveTheirPlaceBackOnce()
    {
        var first = _sessions.TryBeginTransfer(1)!;
        Assert.Null(_sessions.TryBeginTransfer(1));
        first.Dispose();
        first.Dispose();
        Assert.NotNull(_sessions.TryBeginTransfer(1));
        Assert.Null(_sessions.TryBeginTransfer(1));
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("//a/./b//", "/a/b")]
    [InlineData("/a/../../b", "/b")]
    public void Normalize(string path, string expected) => Assert.Equal(expected, ServerFilePaths.Normalize(path));
}
