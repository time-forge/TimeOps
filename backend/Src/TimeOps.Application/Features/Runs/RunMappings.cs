using System.Text.Json;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using ContractStatus = TimeOps.Contracts.Runs.RunStatus;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Application.Features.Runs;

public static class RunMappings
{
    public static ContractStatus ToContract(this DomainStatus status) => status switch
    {
        DomainStatus.Queued => ContractStatus.Queued,
        DomainStatus.Running => ContractStatus.Running,
        DomainStatus.Succeeded => ContractStatus.Succeeded,
        DomainStatus.Failed => ContractStatus.Failed,
        DomainStatus.Cancelled => ContractStatus.Cancelled,
        DomainStatus.Interrupted => ContractStatus.Interrupted,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static DomainStatus ToDomain(this ContractStatus status) => status switch
    {
        ContractStatus.Queued => DomainStatus.Queued,
        ContractStatus.Running => DomainStatus.Running,
        ContractStatus.Succeeded => DomainStatus.Succeeded,
        ContractStatus.Failed => DomainStatus.Failed,
        ContractStatus.Cancelled => DomainStatus.Cancelled,
        ContractStatus.Interrupted => DomainStatus.Interrupted,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static RunResponse ToResponse(this ProvisionRun r) =>
        new(r.Id, r.ServerId, r.ServerName, r.ServerHost, r.Profile, r.CheckMode, r.Status.ToContract(),
            JsonSerializer.Deserialize<Dictionary<string, string>>(r.InputsJson) ?? [],
            r.StepCount, r.CountOk, r.CountChanged, r.CountFailed, r.CountSkipped, r.TriggeredBy, r.QueuedAt, r.StartedAt,
            r.FinishedAt, r.ErrorMessage, r.LastSeq, r.LogTruncated);

    public static RunStepResponse ToResponse(this ProvisionRunStep s) =>
        new(s.Id, s.Sequence, s.StepKey, s.Name, s.Status, s.Message, s.StartedAt, s.FinishedAt, s.DurationMs);
}
