using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Secrets;

public static class SecretMappings
{
    public static WorkspaceSecretResponse ToResponse(this WorkspaceSecret secret, IReadOnlyList<SecretUsageResponse> usedBy, string groupName) =>
        new(secret.Id, secret.Name, secret.Description, secret.Version, secret.CreatedAt, secret.CreatedBy, secret.UpdatedAt, secret.UpdatedBy, usedBy,
            secret.GroupId, groupName);

    public static SecretApplyItemStatus ToContract(this SecretApplyStatus status) => status switch
    {
        SecretApplyStatus.Started => SecretApplyItemStatus.Started,
        SecretApplyStatus.Skipped => SecretApplyItemStatus.Skipped,
        _ => SecretApplyItemStatus.Pending,
    };
}
