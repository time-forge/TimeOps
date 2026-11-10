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

public sealed record ProfileInputResponse(string Name, string Type, bool Required, string? Default, bool Sensitive, string? Description);

/// <summary>A built-in profile. Empty <see cref="SupportedOs"/>/<see cref="SupportedArch"/> = any Linux.</summary>
public sealed record ProfileResponse(
    string Name,
    string Description,
    IReadOnlyList<string> SupportedOs,
    IReadOnlyList<string> SupportedArch,
    IReadOnlyList<ProfileInputResponse> Inputs,
    IReadOnlyList<string> Steps);

/// <summary><see cref="CheckMode"/> true = plan (dry-run): only checks run, nothing changes.</summary>
public sealed record StartRunRequest(string Profile, IReadOnlyDictionary<string, string>? Inputs, bool CheckMode);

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

public sealed record RunDetailResponse(RunResponse Run, IReadOnlyList<RunStepResponse> Steps);

/// <summary>One masked log line. <see cref="Seq"/> is unique and increasing within a run.</summary>
public sealed record RunLogLine(long Seq, Guid? StepId, string Text);
