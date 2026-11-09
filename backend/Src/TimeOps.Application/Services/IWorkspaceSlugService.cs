namespace TimeOps.Application.Services;

/// <summary>Builds unique workspace slugs. Shared by CreateWorkspaceHandler and the default-workspace bootstrap.</summary>
public interface IWorkspaceSlugService
{
    /// <summary>"My Team!" → "my-team"; "my-team-2" when taken, and so on.</summary>
    Task<string> GenerateUniqueAsync(string name, CancellationToken ct);
}
