using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace TimeOps.Api.Extensions;

/// <summary>
/// The Api's console log (docs/security.md SEC-53, spec 2026-12-18-terminal-escapes-design). Same layout as the default
/// formatter (<c>warn: Category[event]</c>, the message indented on the next lines, then the exception), but every control
/// character inside the message and the exception is written as <c>\u001B</c>: log values carry remote text (an SSH,
/// git or helm error), and a terminal showing <c>docker logs</c> or <c>kubectl logs</c> would otherwise run its escape
/// sequences (write the clipboard with OSC 52, clear the screen and print a forged line, overwrite a line with a carriage
/// return). A line feed starts an indented line, a tab stays. The level keeps its colour on a terminal, as before.
/// </summary>
internal sealed class SafeConsoleFormatter(IOptionsMonitor<SimpleConsoleFormatterOptions> options) : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "timeops";

    private const string Padding = "      ";
    private const string LevelSeparator = ": ";
    private const string EventOpen = "[";
    private const string EventClose = "]";
    private const string EscapeFormat = "\\u{0:X4}";
    private const string ColourReset = "\u001b[39m\u001b[22m\u001b[49m";
    private const char LineFeed = '\n';
    private const char CarriageReturn = '\r';
    private const char Tab = '\t';

    private const string TraceLabel = "trce";
    private const string DebugLabel = "dbug";
    private const string InformationLabel = "info";
    private const string WarningLabel = "warn";
    private const string ErrorLabel = "fail";
    private const string CriticalLabel = "crit";
    private const string NoneLabel = "none";
    private const string Grey = "\u001b[37m";
    private const string Green = "\u001b[32m";
    private const string BoldYellow = "\u001b[1m\u001b[33m";
    private const string BlackOnRed = "\u001b[30m\u001b[41m";
    private const string WhiteOnRed = "\u001b[1m\u001b[37m\u001b[41m";

    public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = logEntry.Formatter(logEntry.State, logEntry.Exception);
        if (string.IsNullOrEmpty(message) && logEntry.Exception is null) return;

        var settings = options.CurrentValue;
        var line = new StringBuilder();
        if (settings.TimestampFormat is { } format)
        {
            var now = settings.UseUtcTimestamp ? DateTime.UtcNow : DateTime.Now;
            line.Append(now.ToString(format, CultureInfo.InvariantCulture));
        }
        var (label, colour) = Level(logEntry.LogLevel);
        var coloured = settings.ColorBehavior == LoggerColorBehavior.Enabled
            || (settings.ColorBehavior == LoggerColorBehavior.Default && !Console.IsOutputRedirected);
        line.Append(coloured ? colour + label + ColourReset : label)
            .Append(LevelSeparator).Append(logEntry.Category)
            .Append(EventOpen).Append(logEntry.EventId.Id.ToString(CultureInfo.InvariantCulture)).Append(EventClose)
            .Append(Environment.NewLine);
        if (!string.IsNullOrEmpty(message)) AppendBody(line, message);
        if (logEntry.Exception is { } exception) AppendBody(line, exception.ToString());
        textWriter.Write(line.ToString());
    }

    /// <summary>Indented lines; every control character but the line break and the tab is written as its escape.</summary>
    private static void AppendBody(StringBuilder line, string text)
    {
        line.Append(Padding);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == CarriageReturn && i + 1 < text.Length && text[i + 1] == LineFeed) continue; // a Windows line end
            if (c == LineFeed) line.Append(Environment.NewLine).Append(Padding);
            else if (c == Tab || !char.IsControl(c)) line.Append(c);
            else line.AppendFormat(CultureInfo.InvariantCulture, EscapeFormat, (int)c);
        }
        line.Append(Environment.NewLine);
    }

    /// <summary>The default formatter's labels and colours.</summary>
    private static (string Label, string Colour) Level(LogLevel level) => level switch
    {
        LogLevel.Trace => (TraceLabel, Grey),
        LogLevel.Debug => (DebugLabel, Grey),
        LogLevel.Information => (InformationLabel, Green),
        LogLevel.Warning => (WarningLabel, BoldYellow),
        LogLevel.Error => (ErrorLabel, BlackOnRed),
        LogLevel.Critical => (CriticalLabel, WhiteOnRed),
        _ => (NoneLabel, string.Empty)
    };
}

internal static class SafeConsoleFormatterSetup
{
    /// <summary>
    /// The console writes through <see cref="SafeConsoleFormatter"/> unless the host picked another formatter
    /// (<c>Logging:Console:FormatterName</c> = <c>json</c> escapes everything already).
    /// </summary>
    public static ILoggingBuilder AddSafeConsoleFormatter(this ILoggingBuilder logging)
    {
        logging.AddConsoleFormatter<SafeConsoleFormatter, SimpleConsoleFormatterOptions>();
        logging.Services.Configure<ConsoleLoggerOptions>(o =>
        {
            if (o.FormatterName is null or ConsoleFormatterNames.Simple) o.FormatterName = SafeConsoleFormatter.FormatterName;
        });
        return logging;
    }
}
