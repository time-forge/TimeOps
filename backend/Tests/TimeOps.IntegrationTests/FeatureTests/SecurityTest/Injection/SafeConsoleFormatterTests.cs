using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using TimeOps.Api.Extensions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Injection;

/// <summary>
/// docs/security.md SEC-53: log values carry remote text (an SSH, git or helm error). In <c>docker logs</c> or
/// <c>kubectl logs</c> a terminal would run its escape sequences: write the admin's clipboard (OSC 52), clear the screen
/// and print a forged line, overwrite a line with a carriage return. The console shows them as text.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SafeConsoleFormatterTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Category = "TimeOps.Test";

    private static string Write(string message, Exception? exception = null, LogLevel level = LogLevel.Warning)
    {
        var formatter = new SafeConsoleFormatter(new OptionsMonitorStub(new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled }));
        using var writer = new StringWriter();
        formatter.Write(new LogEntry<string>(level, Category, new EventId(7), message, exception, (s, _) => s), null, writer);
        return writer.ToString();
    }

    private static void AssertNoControl(string written) =>
        Assert.DoesNotContain(written, c => char.IsControl(c) && c != '\n');

    [Theory]
    [InlineData("boom \u001b]52;c;Y3VybCBldmlsfHNo\u0007", "boom \\u001B]52;c;Y3VybCBldmlsfHNo\\u0007")]
    [InlineData("\u001b[2Jinfo: TimeOps.Fake[0]", "\\u001B[2Jinfo: TimeOps.Fake[0]")]
    [InlineData("ok\rFAILED", "ok\\u000DFAILED")]
    [InlineData("a\u009b1Ab", "a\\u009B1Ab")]
    [InlineData("a\0b", "a\\u0000b")]
    public void Message_WithControlCharacters_IsWrittenAsText(string message, string shown)
    {
        var written = Write(message);

        AssertNoControl(written);
        Assert.Contains(shown, written, StringComparison.Ordinal);
    }

    [Fact]
    public void Exception_WithControlCharacters_IsWrittenAsText()
    {
        var written = Write("Run failed", new InvalidOperationException("ssh: \u001b]52;c;eA==\u0007 denied"));

        AssertNoControl(written);
        Assert.Contains("ssh: \\u001B]52;c;eA==\\u0007 denied", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_IsTheDefaultOne_AndALineFeedKeepsTheIndent()
    {
        Assert.Equal($"warn: {Category}[7]\n      first\tline\n      second line\n", Write("first\tline\nsecond line").ReplaceLineEndings("\n"));
        Assert.StartsWith("fail: ", Write("x", level: LogLevel.Error), StringComparison.Ordinal);
    }

    [Fact]
    public void HonestText_IsUnchanged() =>
        Assert.Contains("Đã cài xong 🚀 on prod-1", Write("Đã cài xong 🚀 on prod-1"), StringComparison.Ordinal);

    [Fact]
    public void TheApi_WritesItsConsoleThroughIt() =>
        Assert.Equal(SafeConsoleFormatter.FormatterName, api.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue.FormatterName);

    private sealed class OptionsMonitorStub(SimpleConsoleFormatterOptions value) : IOptionsMonitor<SimpleConsoleFormatterOptions>
    {
        public SimpleConsoleFormatterOptions CurrentValue => value;
        public SimpleConsoleFormatterOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SimpleConsoleFormatterOptions, string?> listener) => NullScope.Instance;

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }
}
