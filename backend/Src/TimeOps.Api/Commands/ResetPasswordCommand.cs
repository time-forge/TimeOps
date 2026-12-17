using System.Text;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;

namespace TimeOps.Api.Commands;

/// <summary>Console streams of a command; tests pass their own (no real terminal).</summary>
public sealed record CommandConsole(TextReader In, TextWriter Out, TextWriter Error, Func<string, string?> ReadHidden, bool InputRedirected)
{
    /// <summary>The process console; the hidden prompt echoes nothing (no password on screen or in scrollback).</summary>
    public static CommandConsole System() =>
        new(Console.In, Console.Out, Console.Error, ReadHiddenLine, Console.IsInputRedirected);

    private static string? ReadHiddenLine(string prompt)
    {
        Console.Write(prompt);
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0) text.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
        Console.WriteLine();
        return text.ToString();
    }
}

/// <summary>
/// <c>TimeOps.Api reset-password --email &lt;email&gt; [--password-stdin | --password-file &lt;path&gt;]</c>: sets a new
/// password for a user who cannot sign in, using the Api's own configuration and database. Asks for the password twice
/// without echo; <c>--password-stdin</c> / <c>--password-file</c> read it for scripts and Kubernetes Jobs. The password
/// never appears in arguments, output or logs.
/// </summary>
public static class ResetPasswordCommand
{
    public const string Name = "reset-password";
    private const string EmailOption = "--email";
    private const string PasswordStdinOption = "--password-stdin";
    private const string PasswordFileOption = "--password-file";
    private const string HelpOption = "--help";
    private const char OptionValueSeparator = '=';

    private const string Usage = """
        Usage: TimeOps.Api reset-password --email <email> [--password-stdin | --password-file <path>]

        Sets a new password for an existing user, unlocks the account, turns two-factor authentication off and ends
        the user's other sessions (within 5 minutes). Uses the same configuration and database as the Api.

          --email <email>          the user's email
          --password-stdin         read the new password from standard input (scripts, docker exec without -t)
          --password-file <path>   read the new password from a file (a mounted Kubernetes Secret)
        Without either option the password is asked twice without echo.
        """;
    private const string PasswordPrompt = "New password: ";
    private const string ConfirmPrompt = "Confirm password: ";
    private const string Mismatch = "The passwords do not match.";
    private const string NoTerminal = "No terminal to ask for the password: use --password-stdin or --password-file.";
    private const string BothSources = "Use either --password-stdin or --password-file, not both.";
    private const string Done = "Password reset for {0}. The account is unlocked and two-factor authentication is off; its other sessions end within 5 minutes.";
    private const string FailedPrefix = "reset-password failed: ";
    private const string FieldLine = "  {0}: {1}";
    private const string DatabaseHint = "Check the database settings, and start the Api once so it creates or migrates the database.";

    public static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, CommandConsole console, CancellationToken ct)
    {
        if (!TryParse(args, out var options) || options.Help)
        {
            (options.Help ? console.Out : console.Error).WriteLine(Usage);
            return options.Help ? ExitCodes.Ok : ExitCodes.Usage;
        }
        if (options.Stdin && options.File is not null)
        {
            console.Error.WriteLine(BothSources);
            return ExitCodes.Usage;
        }

        var password = await ReadPasswordAsync(options, console, ct);
        if (password is null) return ExitCodes.Failed;

        FluentResults.Result result;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var recovery = scope.ServiceProvider.GetRequiredService<IAccountRecoveryService>();
            result = await recovery.ResetPasswordAsync(new ResetPasswordRequest(options.Email!, password), ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Typically a database the Api has not created or migrated yet (the command never migrates). Provider
            // messages can quote connection details, so only the exception type and the innermost message's type show.
            console.Error.WriteLine(FailedPrefix + (error.GetBaseException() is var root && root != error
                ? $"{error.GetType().Name} ({root.GetType().Name})" : error.GetType().Name));
            console.Error.WriteLine(DatabaseHint);
            return ExitCodes.Failed;
        }
        if (result.IsSuccess)
        {
            console.Out.WriteLine(Done, options.Email!.Trim());
            return ExitCodes.Ok;
        }

        foreach (var error in result.Errors)
        {
            console.Error.WriteLine(FailedPrefix + error.Message);
            if (error is AppError { Details: { } details })
                foreach (var (field, messages) in details)
                    foreach (var message in messages)
                        console.Error.WriteLine(FieldLine, field, message);
        }
        return ExitCodes.Failed;
    }

    private static async Task<string?> ReadPasswordAsync(Options options, CommandConsole console, CancellationToken ct)
    {
        if (options.Stdin) return TrimLineEnd(await console.In.ReadToEndAsync(ct));
        if (options.File is not null)
        {
            try
            {
                return TrimLineEnd(await File.ReadAllTextAsync(options.File, ct));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                console.Error.WriteLine(FailedPrefix + error.Message);
                return null;
            }
        }
        if (console.InputRedirected)
        {
            console.Error.WriteLine(NoTerminal);
            return null;
        }

        var password = console.ReadHidden(PasswordPrompt);
        if (password != console.ReadHidden(ConfirmPrompt))
        {
            console.Error.WriteLine(Mismatch);
            return null;
        }
        return password;
    }

    /// <summary>`echo` and Secret files end with a newline that is not part of the password; nothing else is trimmed.</summary>
    private static string TrimLineEnd(string text) => text.TrimEnd('\r', '\n');

    private sealed record Options(string? Email, bool Stdin, string? File, bool Help);

    private static bool TryParse(IReadOnlyList<string> args, out Options options)
    {
        string? email = null, file = null;
        bool stdin = false, help = false;
        options = new Options(null, false, null, false);
        for (var i = 0; i < args.Count; i++)
        {
            var (name, inline) = Split(args[i]);
            switch (name)
            {
                case EmailOption:
                    email = inline ?? (++i < args.Count ? args[i] : null);
                    if (email is null) return false;
                    break;
                case PasswordFileOption:
                    file = inline ?? (++i < args.Count ? args[i] : null);
                    if (file is null) return false;
                    break;
                case PasswordStdinOption when inline is null:
                    stdin = true;
                    break;
                case HelpOption when inline is null:
                    help = true;
                    break;
                default:
                    return false;
            }
        }
        options = new Options(email, stdin, file, help);
        return help || !string.IsNullOrWhiteSpace(email);
    }

    private static (string Name, string? Value) Split(string arg)
    {
        var at = arg.IndexOf(OptionValueSeparator);
        return at < 0 ? (arg, null) : (arg[..at], arg[(at + 1)..]);
    }
}

/// <summary>Process exit codes of host commands.</summary>
public static class ExitCodes
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Usage = 2;
}
