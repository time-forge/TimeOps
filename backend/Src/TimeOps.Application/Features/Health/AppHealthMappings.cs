using TimeOps.Contracts.Health;
using TimeOps.Domains.Entities;
using ContractKind = TimeOps.Contracts.Health.AppHealthKind;
using ContractReason = TimeOps.Contracts.Health.AppHealthReason;
using ContractState = TimeOps.Contracts.Health.AppHealthState;

namespace TimeOps.Application.Features.Health;

public static class AppHealthMappings
{
    public static AppHealthResponse ToResponse(this AppHealthRecord record) =>
        new(Enum.Parse<ContractKind>(record.Kind.ToString()), record.AppId, Enum.Parse<ContractState>(record.State.ToString()),
            Enum.Parse<ContractReason>(record.Reason.ToString()), record.Message, AppHealthReport.ReadMetadata(record.MetadataJson),
            record.CheckedAt, record.ChangedAt, record.ConsecutiveFailures);

    public static TimeOps.Domains.Entities.AppHealthKind ToDomain(this ContractKind kind) =>
        Enum.Parse<TimeOps.Domains.Entities.AppHealthKind>(kind.ToString());
}
