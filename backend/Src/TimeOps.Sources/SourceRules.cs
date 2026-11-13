namespace TimeOps.Sources;

/// <summary>The engine's input rules for callers that validate early (forms, API validators); same checks the engine runs.</summary>
public static class SourceRules
{
    /// <summary>Branch, tag, <c>refs/…</c> or full SHA; no leading '-', whitespace, "..", or ~ ^ : \ ? * [.</summary>
    public static bool IsValidRevision(string revision) => Holds(() => SourceInput.ValidateRevision(revision));

    /// <summary>Empty (repository root) or a relative '/'-separated path without '.' or '..' segments.</summary>
    public static bool IsValidPath(string? path) => Holds(() => SourceInput.NormalizeSubPath(path));

    private static bool Holds(Action check)
    {
        try
        {
            check();
            return true;
        }
        catch (SourceException)
        {
            return false;
        }
    }
}
