using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Apps;
using TimeOps.Domains.Entities;
using ContractMode = TimeOps.Contracts.Apps.AppRunMode;
using DomainMode = TimeOps.Domains.Entities.AppRunMode;

namespace TimeOps.Application.Features.Apps;

public static class AppRunMappings
{
    public static ContractMode ToContract(this DomainMode mode) => mode switch
    {
        DomainMode.Apply => ContractMode.Apply,
        DomainMode.Uninstall => ContractMode.Uninstall,
        _ => ContractMode.Plan,
    };

    public static DomainMode ToDomain(this ContractMode mode) => mode switch
    {
        ContractMode.Apply => DomainMode.Apply,
        ContractMode.Uninstall => DomainMode.Uninstall,
        _ => DomainMode.Plan,
    };

    public static AppRunResponse ToResponse(this AppRun run) =>
        new(run.Id, run.AppId, run.ClusterId, run.AppName, run.Namespace, run.Mode.ToContract(), run.Status.ToContract(),
            run.SourceType.ToContract(), run.Chart, run.Version, run.Revision, run.CountCreated, run.CountUpdated, run.CountUnchanged,
            run.CountConflict, run.CountPruned, run.CountFailed, run.TriggeredBy, run.QueuedAt, run.StartedAt, run.FinishedAt,
            run.ErrorMessage, run.LastSeq, run.LogTruncated, run.CommitSha, run.CommitRef, run.CommitSubject, run.SourcePath,
            run.SourceRevision);

    /// <param name="source">The run's decrypted YAML and values.</param>
    public static AppRunSnapshotResponse ToSnapshotResponse(this AppRun run, AppSourceText source) =>
        new(run.SourceType.ToContract(), run.RepoUrl, run.Chart, run.Version, source.ValuesYaml, source.Yaml, source.Unreadable,
            run.ManagedSecretName, run.ManagedSecretKeys());
}

/// <summary>Owner kinds of source snapshots (<c>TimeOps.Sources</c> <c>WorkOwner.Kind</c>): who may still need a work directory.</summary>
public static class SourceOwners
{
    /// <summary>An application run's snapshot; owner id = run id (active while the run is queued or running).</summary>
    public const string AppRun = "app-run";
}

/// <summary>Steps the execution opens itself; the engine adds <c>ApplySteps</c> (Apply, Wait for health, Prune, Delete, Wait for deletion).</summary>
public static class AppRunSteps
{
    public const string Connect = "Connect";
    public const string FetchSource = "Fetch source";
    public const string Render = "Render";
    public const string Plan = "Plan";
}
