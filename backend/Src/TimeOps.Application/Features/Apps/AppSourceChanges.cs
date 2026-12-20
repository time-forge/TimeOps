using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Apps;

/// <summary>Whether an application's current source differs from what its last successful apply deployed.</summary>
public static class AppSourceChanges
{
    /// <param name="current">The application's YAML and values, decrypted.</param>
    /// <param name="applied">The last successful apply's YAML and values, decrypted.</param>
    /// <remarks>
    /// YAML and values are compared decrypted: every save encrypts again, so equal text has another ciphertext. When either
    /// side does not decrypt, the ciphertexts are compared (a re-saved source then counts as changed, never the reverse).
    /// </remarks>
    public static bool Changed(App app, AppRun lastApply, AppSourceText current, AppSourceText applied)
    {
        var sourceDiffers = current.Unreadable || applied.Unreadable
            ? app.YamlCiphertext != lastApply.YamlCiphertext || app.ValuesCiphertext != lastApply.ValuesCiphertext
            : current.Yaml != applied.Yaml || current.ValuesYaml != applied.ValuesYaml;
        return sourceDiffers
               || app.SourceType != lastApply.SourceType
               || app.RepoUrl != lastApply.RepoUrl
               || app.Chart != lastApply.Chart
               || app.Version != lastApply.Version
               // Git: the configured source, not the branch's tip (a new commit shows up only when a run fetches it).
               || app.SourceRepositoryId != lastApply.SourceRepositoryId
               || app.SourcePath != lastApply.SourcePath
               || app.SourceRevision != AppliedRevision(app, lastApply)
               || !app.ValueFiles().SequenceEqual(lastApply.ValueFiles(), StringComparer.Ordinal)
               || app.ManagedSecretName != lastApply.ManagedSecretName
               || !app.ManagedSecretKeys().SequenceEqual(lastApply.ManagedSecretKeys(), StringComparer.Ordinal)
               || !app.VariableGroupIds().SequenceEqual(lastApply.VariableGroupIds());
    }

    /// <summary>
    /// The revision the last apply was configured with. Runs from before <see cref="AppRun.ConfiguredRevision"/> only
    /// kept the commit they pinned (an apply from a plan, or a rollback); that cannot be told apart from the
    /// configuration any more, so it counts as unchanged rather than marking every such application out of sync.
    /// </summary>
    private static string? AppliedRevision(App app, AppRun lastApply) =>
        lastApply.ConfiguredRevision
        ?? (lastApply.CommitSha is not null && lastApply.SourceRevision == lastApply.CommitSha
            ? app.SourceRevision
            : lastApply.SourceRevision);
}
