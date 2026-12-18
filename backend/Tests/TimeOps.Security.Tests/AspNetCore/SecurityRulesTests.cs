using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeOps.Security.AspNetCore.Rules;
using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.Security.Tests.Rules.TestRules;

namespace TimeOps.Security.Tests.AspNetCore;

/// <summary>The registered services, the start, the refresh and the middleware together, without a web server.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SecurityRulesTests
{
    private const int Limit = 5;
    private const int RefreshTimeoutMs = 10_000;
    private const string Builds = "/api/v1/builds";
    private const string Health = "/healthz";
    private const string Client = "203.0.113.1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RuleDefinition Limited(string path, RuleAction action = RuleAction.Block, int limit = Limit, int seconds = 60) =>
        Rule([Condition(RuleField.Path, RuleOperator.StartsWith, path)]) with
        {
            Name = $"Limit {path}", Action = action, RateLimit = new RateLimit(limit, TimeSpan.FromSeconds(seconds)),
        };

    [Fact]
    public async Task Request_OverTheLimit_IsRefusedWithRetryAfter()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds)]);
        await app.SendAsync(Builds, times: Limit);

        var refused = await app.SendAsync(Builds);

        Assert.Equal(StatusCodes.Status429TooManyRequests, refused.Response.StatusCode);
        Assert.InRange(int.Parse(refused.Response.Headers.RetryAfter.ToString()), 1, 60);
        Assert.Equal(Limit, app.Reached);
        Assert.Equal(1, app.Refused);
    }

    [Fact]
    public async Task Request_NotMatching_IsNotCounted()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds)]);

        var last = await app.SendAsync("/api/v1/servers", times: Limit + 1);

        Assert.Equal(StatusCodes.Status200OK, last.Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds)).Response.StatusCode);
    }

    [Fact]
    public async Task Request_FromAnotherClient_IsNotAffected()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds)]);
        await app.SendAsync(Builds, times: Limit + 1);

        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds, client: "203.0.113.2")).Response.StatusCode);
    }

    [Fact]
    public async Task Request_MatchingSeveralRules_CountsInEach()
    {
        // The wide rule is used up by requests the narrow one counts too; the order does not matter.
        await using var app = await TestApp.StartAsync([Limited(Builds, limit: 100), Limited("/api")]);
        await app.SendAsync(Builds, times: Limit);

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await app.SendAsync("/api/v1/servers")).Response.StatusCode);
    }

    [Fact]
    public async Task Request_RefusedByTwoRules_WaitsForTheLongerOne()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds, seconds: 10), Limited("/api", seconds: 3600)]);
        await app.SendAsync(Builds, times: Limit);

        var refused = await app.SendAsync(Builds);

        Assert.InRange(int.Parse(refused.Response.Headers.RetryAfter.ToString()), 3000, 3600);
    }

    [Fact]
    public async Task LogRule_OverTheLimit_LetsRequestsPassAndLogsOncePerClient()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds, RuleAction.Log)]);

        await app.SendAsync(Builds, times: Limit + 10);
        await app.SendAsync(Builds, times: Limit + 10, client: "203.0.113.2");

        Assert.Equal(2 * (Limit + 10), app.Reached);
        Assert.Equal(2, app.Logs.Count(line => line.Contains($"Limit {Builds}", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task BlockRule_OverTheLimit_LogsOncePerClientWithoutThePath()
    {
        // The path is the client's text: it could hold line breaks (forged log lines) or a secret.
        await using var app = await TestApp.StartAsync([Limited("/api")]);

        await app.SendAsync("/api/secret\nforged", times: Limit + 10);

        var line = Assert.Single(app.Logs, l => l.Contains("Limit /api", StringComparison.Ordinal));
        Assert.Contains(Client, line, StringComparison.Ordinal);
        Assert.DoesNotContain("forged", line, StringComparison.Ordinal);
    }

    private static RuleDefinition Addresses(RuleOperator op, RuleAction action, params string[] values) =>
        Custom([Condition(RuleField.ClientIp, op, values)]) with { Action = action };

    [Fact]
    public async Task Allowlist_RefusesEveryoneElse_FromTheFirstRequest()
    {
        await using var app = await TestApp.StartAsync([Addresses(RuleOperator.NotIn, RuleAction.Block, "203.0.113.7", "2001:db8:1::/48")]);

        foreach (var allowed in new[] { "203.0.113.7", "::ffff:203.0.113.7", "2001:db8:1:2::9" })
            Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds, allowed)).Response.StatusCode);
        foreach (var refused in new[] { Client, "::ffff:203.0.113.1", "2001:db8:2::9", "127.0.0.1" })
            Assert.Equal(StatusCodes.Status403Forbidden, (await app.SendAsync(Builds, refused)).Response.StatusCode);

        Assert.Equal((3, 4, 0), (app.Reached, app.Blocked, app.Refused));
        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Health)).Response.StatusCode);
    }

    [Fact]
    public async Task Blocklist_RefusesOnlyItsAddresses()
    {
        await using var app = await TestApp.StartAsync([Addresses(RuleOperator.In, RuleAction.Block, "203.0.113.0/24")]);

        Assert.Equal(StatusCodes.Status403Forbidden, (await app.SendAsync(Builds)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds, "198.51.100.1")).Response.StatusCode);
    }

    [Fact]
    public async Task CustomLogRule_RefusesNobody_AndLogsOncePerClient()
    {
        await using var app = await TestApp.StartAsync([Addresses(RuleOperator.NotIn, RuleAction.Log, "10.0.0.0/8")]);

        var last = await app.SendAsync("/api/secret", times: 10);

        Assert.Equal(StatusCodes.Status200OK, last.Response.StatusCode);
        var line = Assert.Single(app.Logs, l => l.Contains("Custom rule", StringComparison.Ordinal));
        Assert.Contains(Client, line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomRules_OrderDoesNotMatter_AndBlockedRequestsAreNotCounted(bool reversed)
    {
        var log = Addresses(RuleOperator.In, RuleAction.Log, Client) with { Name = "Watched" };
        var block = Addresses(RuleOperator.In, RuleAction.Block, Client) with { Name = "Blocked" };
        var limited = Limited(Builds);
        RuleDefinition[] rules = reversed ? [limited, log, block] : [block, log, limited];
        await using var app = await TestApp.StartAsync(rules);

        Assert.Equal(StatusCodes.Status403Forbidden, (await app.SendAsync(Builds, times: Limit + 1)).Response.StatusCode);
        Assert.Contains(app.Logs, l => l.Contains("Watched", StringComparison.Ordinal));

        app.Source.Rules = [limited];
        await app.Snapshot.ReloadAsync(Ct);
        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds, times: Limit)).Response.StatusCode);
    }

    [Fact]
    public async Task ExemptPath_IsNeverLimited()
    {
        await using var app = await TestApp.StartAsync([Limited("/")]);

        var last = await app.SendAsync(Health, times: Limit + 1);

        Assert.Equal(StatusCodes.Status200OK, last.Response.StatusCode);
        // Only the probe itself, not what merely starts like it.
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await app.SendAsync(Health + "/x", times: Limit + 1)).Response.StatusCode);
    }

    [Fact]
    public async Task Reload_AppliesNewRulesWithoutARestart()
    {
        await using var app = await TestApp.StartAsync([]);
        await app.SendAsync(Builds, times: Limit + 1);

        app.Source.Rules = [Limited(Builds)];
        await app.Snapshot.ReloadAsync(Ct);
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await app.SendAsync(Builds, times: Limit + 1)).Response.StatusCode);

        app.Source.Rules = [];
        await app.Snapshot.ReloadAsync(Ct);
        Assert.Equal(StatusCodes.Status200OK, (await app.SendAsync(Builds)).Response.StatusCode);
    }

    [Fact(Timeout = RefreshTimeoutMs)]
    public async Task Refresh_PicksUpAChangeMadeElsewhere()
    {
        await using var app = await TestApp.StartAsync([], refresh: TimeSpan.FromMilliseconds(10));

        app.Source.Rules = [Limited(Builds)];
        while (app.Snapshot.Value.RateLimits.Count == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = RefreshTimeoutMs)]
    public async Task Refresh_AfterAFailure_KeepsTheRulesAndGoesOn()
    {
        await using var app = await TestApp.StartAsync([Limited(Builds)], refresh: TimeSpan.FromMilliseconds(10));

        app.Source.Failing = true;
        var loads = app.Source.Loads;
        while (app.Source.Loads < loads + 3) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Single(app.Snapshot.Value.RateLimits);

        app.Source.Rules = [];
        app.Source.Failing = false;
        while (app.Snapshot.Value.RateLimits.Count > 0) await Task.Delay(5, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Start_WhenTheSourceFails_UsesTheInitialRules()
    {
        await using var app = await TestApp.StartAsync([], initial: [Limited(Builds)], failing: true);

        Assert.Equal(StatusCodes.Status429TooManyRequests, (await app.SendAsync(Builds, times: Limit + 1)).Response.StatusCode);
    }

    [Fact]
    public async Task Start_WithAnInvalidStoredRule_LogsItAndAppliesTheOthers()
    {
        var invalid = Rule() with { Name = "Broken" };
        await using var app = await TestApp.StartAsync([invalid, Limited(Builds)]);

        Assert.Single(app.Snapshot.Value.RateLimits);

        await app.Snapshot.ReloadAsync(Ct); // the refresh reads it again and again: one line, not one per round
        Assert.Single(app.Logs, line => line.Contains(invalid.Id.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public void AddSecurityRules_WithInvalidInitialRule_Throws() =>
        // The application's own rules are code: a mistake there must not wait for production.
        Assert.Throws<ArgumentException>(() =>
            new ServiceCollection().AddSecurityRules(options => options.InitialRules = [Rule()]));

    [Fact]
    public void AddSecurityRules_WithoutOptions_StartsWithNoRules()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddScoped<IRuleSource, FakeSource>()
            .AddSecurityRules()
            .BuildServiceProvider(validateScopes: true);

        var rules = services.GetRequiredService<Snapshot<RuleSet>>().Value;

        Assert.Empty(rules.Custom);
        Assert.Empty(rules.RateLimits);
    }

    private sealed class FakeSource : IRuleSource
    {
        private int _loads;

        public volatile IReadOnlyList<RuleDefinition> Rules = [];
        public volatile bool Failing;

        public int Loads => Volatile.Read(ref _loads);

        public Task<IReadOnlyList<RuleDefinition>> LoadAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _loads);
            return Failing ? throw new IOException("The source is down.") : Task.FromResult(Rules);
        }
    }

    private sealed class TestApp : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly RequestDelegate _pipeline;
        private readonly ListLogger _logger;
        private int _reached;
        private int _refused;
        private int _blocked;

        private TestApp(ServiceProvider services, FakeSource source, ListLogger logger, Func<TestApp, RequestDelegate> pipeline)
        {
            _services = services;
            _logger = logger;
            Source = source;
            _pipeline = pipeline(this);
        }

        public FakeSource Source { get; }
        public Snapshot<RuleSet> Snapshot => _services.GetRequiredService<Snapshot<RuleSet>>();
        public int Reached => _reached;
        public int Refused => _refused;
        public int Blocked => _blocked;
        public IReadOnlyList<string> Logs => _logger.Lines;

        public static async Task<TestApp> StartAsync(IReadOnlyList<RuleDefinition> rules, TimeSpan? refresh = null,
            IReadOnlyList<RuleDefinition>? initial = null, bool failing = false)
        {
            var source = new FakeSource { Rules = rules, Failing = failing };
            var logger = new ListLogger();
            TestApp? app = null;
            var services = new ServiceCollection()
                .AddLogging(logging => logging.AddProvider(logger))
                .AddScoped<IRuleSource>(_ => source) // scoped, like a source over a database
                .AddSecurityRules(options =>
                {
                    options.InitialRules = initial ?? [];
                    options.RefreshInterval = refresh ?? TimeSpan.FromHours(1);
                    options.ExemptPaths.Add(Health);
                    options.OnBlocked = _ =>
                    {
                        Interlocked.Increment(ref app!._blocked);
                        return Task.CompletedTask;
                    };
                    options.OnRefused = _ =>
                    {
                        Interlocked.Increment(ref app!._refused);
                        return Task.CompletedTask;
                    };
                })
                .BuildServiceProvider(validateScopes: true);
            app = new TestApp(services, source, logger, self =>
            {
                var builder = new ApplicationBuilder(services);
                builder.UseSecurityRules();
                builder.Run(_ =>
                {
                    Interlocked.Increment(ref self._reached);
                    return Task.CompletedTask;
                });
                return builder.Build();
            });
            foreach (var hosted in services.GetServices<IHostedService>()) await hosted.StartAsync(Ct);
            return app;
        }

        /// <summary>Sends the request <paramref name="times"/> times; returns the last one.</summary>
        public async Task<HttpContext> SendAsync(string path, string client = Client, int times = 1)
        {
            HttpContext context = null!;
            for (var i = 0; i < times; i++)
            {
                context = new DefaultHttpContext { RequestServices = _services };
                context.Request.Method = HttpMethods.Get;
                context.Request.Path = path;
                context.Connection.RemoteIpAddress = IPAddress.Parse(client);
                await _pipeline(context);
            }
            return context;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var hosted in _services.GetServices<IHostedService>()) await hosted.StopAsync(CancellationToken.None);
            await _services.DisposeAsync();
        }
    }

    private sealed class ListLogger : ILoggerProvider, ILogger
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines
        {
            get { lock (_lines) return [.. _lines]; }
        }

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_lines) _lines.Add(formatter(state, exception));
        }

        public void Dispose()
        {
        }
    }
}
