using TimeOps.Contracts.Common;

namespace TimeOps.Contracts.Runs;

public enum RunStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Interrupted,
}

/// <summary>
/// Runs <see cref="Yaml"/> (a template's, a workspace profile's, or edited in the browser): it is parsed when the run starts
/// and stored on the run. <see cref="ProfileId"/> / <see cref="Template"/> only record where it came from.
/// <see cref="CheckMode"/> true = plan (dry-run): only reads run, nothing changes.
/// </summary>
public sealed record StartRunRequest(
    string Yaml,
    IReadOnlyDictionary<string, string>? Inputs,
    bool CheckMode,
    Guid? ProfileId = null,
    string? Template = null);

/// <summary>A run. <see cref="Inputs"/> shows sensitive values as "****". <see cref="LastSeq"/>: last stored log line.</summary>
public sealed record RunResponse(
    Guid Id,
    Guid ServerId,
    string ServerName,
    string ServerHost,
    string Profile,
    bool CheckMode,
    RunStatus Status,
    IReadOnlyDictionary<string, string> Inputs,
    int StepCount,
    int CountOk,
    int CountChanged,
    int CountFailed,
    int CountSkipped,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    long LastSeq,
    bool LogTruncated);

/// <summary>Status: "running" | "ok" | "changed" | "failed" | "skipped".</summary>
public sealed record RunStepResponse(
    Guid Id,
    int Sequence,
    string Key,
    string Name,
    string Status,
    string? Message,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int? DurationMs);

/// <summary><see cref="ProfileYaml"/>: the exact YAML this run executed (null for runs created before snapshots).</summary>
public sealed record RunDetailResponse(RunResponse Run, IReadOnlyList<RunStepResponse> Steps, string? ProfileYaml);

/// <summary>One masked log line. <see cref="Seq"/> is unique and increasing within a run.</summary>
public sealed record RunLogLine(long Seq, Guid? StepId, string Text);

/// <summary>
/// Runs list query (<c>GET …/runs?page=&amp;pageSize=&amp;status=&amp;checkMode=&amp;search=</c>), newest first.
/// <see cref="Status"/> is a <see cref="RunStatus"/> name as the API writes it (<c>failed</c>; case-insensitive).
/// <see cref="Search"/> matches the profile or server name, case-insensitively. <see cref="SortBy"/> is a field of the
/// response (<c>profile</c>, <c>serverName</c>); without it, newest first.
/// </summary>
public sealed record RunListRequest(int? Page, int? PageSize, string? Status, bool? CheckMode, string? Search,
    string? SortBy = null, bool? SortDesc = null)
{

    public const int DefaultPageSize = Paging.DefaultPageSize;
    public const int SearchMaxLength = Paging.SearchMaxLength;

    /// <summary>The status filter, or null when absent or not a status name.</summary>
    public RunStatus? ParsedStatus => Paging.ParseName<RunStatus>(Status);
}

/// <summary>Deletes several finished runs at once: all of them or none. Duplicates are ignored.</summary>
public sealed record DeleteRunsRequest(IReadOnlyList<Guid> Ids)
{
    public const int MaxIds = 100;
}
