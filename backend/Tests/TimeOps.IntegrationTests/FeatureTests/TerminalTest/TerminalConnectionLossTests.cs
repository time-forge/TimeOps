using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Terminal;
using TimeOps.Infra.Services.Terminal;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Provisioning.Ssh;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.TerminalTest;

/// <summary>A shell whose connection breaks under a write or a resize is closed and forgotten, whichever way the transport reports it.</summary>
public sealed class TerminalConnectionLossTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static readonly TerminalSize Size = new(80, 24);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Exception Error(string kind) => kind switch
    {
        "ssh" => new SshConnectException(SshFailure.Unreachable, "gone"),
        "io" => new IOException("gone"),
        "web socket" => new WebSocketException("gone"),
        "disposed" => new ObjectDisposedException("stream"),
        _ => new InvalidOperationException("a bug"),
    };

    private async Task<(ITerminalService Service, Guid Id, BrokenSession Session, string Connection)> OpenAsync(string kind)
    {
        _ = api.Server;
        var service = api.Services.CreateScope().ServiceProvider.GetRequiredService<ITerminalService>();
        var connection = Guid.NewGuid().ToString("N");
        var session = new BrokenSession(Error(kind));
        var opened = await service.AttachAsync(session, "test", new TerminalOwner(connection, Guid.NewGuid()), null, Ct);
        return (service, opened.Value, session, connection);
    }

    [Theory]
    [InlineData("ssh")]
    [InlineData("io")]
    [InlineData("web socket")]
    [InlineData("disposed")]
    public async Task WriteOrResize_ConnectionLost_ClosesTheSession(string kind)
    {
        var sessions = api.Services.GetRequiredService<ITerminalSessions>();

        var write = await OpenAsync(kind);
        Assert.True((await write.Service.WriteAsync(write.Id, write.Connection, "ls\r", Ct)).IsSuccess);
        Assert.Null(sessions.Find(write.Id));
        Assert.True(write.Session.Disposed);

        var resize = await OpenAsync(kind);
        Assert.True((await resize.Service.ResizeAsync(resize.Id, resize.Connection, Size)).IsSuccess);
        Assert.Null(sessions.Find(resize.Id));
        Assert.True(resize.Session.Disposed);
    }

    [Fact]
    public async Task Write_OtherException_IsNotTreatedAsALostConnection()
    {
        var (service, id, _, connection) = await OpenAsync("bug");

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.WriteAsync(id, connection, "ls\r", Ct));

        Assert.NotNull(api.Services.GetRequiredService<ITerminalSessions>().Find(id));
        await service.CloseAsync(id, connection);
    }

    [Fact]
    public void Sessions_TotalLimit_CountsEveryConnection()
    {
        var sessions = new InMemoryTerminalSessions();
        static TerminalEntry Entry(string connection) =>
            new(Guid.NewGuid(), new TerminalOwner(connection, Guid.NewGuid()), "test", new BrokenSession(Error("io")), DateTime.UtcNow);

        Assert.True(sessions.TryAdd(Entry("a"), maxPerConnection: 5, maxTotal: 2));
        Assert.True(sessions.TryAdd(Entry("b"), maxPerConnection: 5, maxTotal: 2));
        Assert.False(sessions.TryAdd(Entry("c"), maxPerConnection: 5, maxTotal: 2));
    }

    /// <summary>Open and silent until a write or a resize, which fails with <paramref name="error"/>.</summary>
    private sealed class BrokenSession(Exception error) : ITerminalSession
    {
        public bool Disposed { get; private set; }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct) => ValueTask.FromException(error);

        public void Resize(TerminalSize size) => throw error;

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
