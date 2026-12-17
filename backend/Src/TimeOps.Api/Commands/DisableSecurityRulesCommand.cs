using TimeOps.Application.Features.SecurityRules;

namespace TimeOps.Api.Commands;

/// <summary>
/// <c>TimeOps.Api disable-security-rules</c>: switches off every security rule people created, for when one of them locks
/// everyone out of the UI. Access to the host is the authorization, as with <see cref="ResetPasswordCommand"/>.
/// </summary>
public static class DisableSecurityRulesCommand
{
    public const string Name = "disable-security-rules";
    private const string HelpOption = "--help";

    private const string Usage = """
        Usage: TimeOps.Api disable-security-rules

        Switches off every security rule you created; system rules such as the sign-in limit stay on. Nothing is
        deleted: switch the rules on again in the UI. A running Api follows within 30 seconds. Uses the same
        configuration and database as the Api.
        """;
    private const string NothingToDo = "No security rule was on.";
    private const string RuleLine = "Switched off: {0}";
    private const string Done = "A running Api follows within 30 seconds.";
    private const string FailedPrefix = "disable-security-rules failed: ";
    private const string DatabaseHint =
        "Check the database settings. Without the database, start the Api with " + SecurityOptions.RulesEnabledSetting + "=false.";

    public static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, CommandConsole console, CancellationToken ct)
    {
        if (args.Count > 0)
        {
            var help = args is [HelpOption];
            (help ? console.Out : console.Error).WriteLine(Usage);
            return help ? ExitCodes.Ok : ExitCodes.Usage;
        }

        FluentResults.Result<IReadOnlyList<string>> result;
        try
        {
            await using var scope = services.CreateAsyncScope();
            result = await scope.ServiceProvider.GetRequiredService<ISecurityRuleService>().DisableAllAsync(ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Provider messages can quote connection details: only the type shows.
            console.Error.WriteLine(FailedPrefix + error.GetBaseException().GetType().Name);
            console.Error.WriteLine(DatabaseHint);
            return ExitCodes.Failed;
        }
        if (result.IsFailed)
        {
            foreach (var error in result.Errors) console.Error.WriteLine(FailedPrefix + error.Message);
            return ExitCodes.Failed;
        }

        foreach (var name in result.Value) console.Out.WriteLine(RuleLine, name);
        console.Out.WriteLine(result.Value.Count == 0 ? NothingToDo : Done);
        return ExitCodes.Ok;
    }
}
