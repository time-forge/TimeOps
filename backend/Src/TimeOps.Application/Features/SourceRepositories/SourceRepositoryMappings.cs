using System.Text.Json;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Sources;
using ContractAuthType = TimeOps.Contracts.SourceRepositories.SourceAuthType;
using DomainAuthType = TimeOps.Domains.Entities.SourceAuthType;

namespace TimeOps.Application.Features.SourceRepositories;

public static class SourceRepositoryMappings
{
    public static SourceRepositoryResponse ToResponse(this SourceRepository repository) =>
        new(repository.Id, repository.Name, repository.Url, repository.Description, repository.AuthType.ToContract(), repository.Username,
            repository.HasToken, repository.LastTestedAt, repository.LastTestOk, repository.LastTestMessage, repository.LastTestSha,
            repository.CreatedAt, repository.CreatedBy, repository.UpdatedAt, repository.UpdatedBy);

    public static ContractAuthType ToContract(this DomainAuthType authType) => authType switch
    {
        DomainAuthType.None => ContractAuthType.None,
        DomainAuthType.Token => ContractAuthType.Token,
        _ => throw new ArgumentOutOfRangeException(nameof(authType), authType, null),
    };

    public static DomainAuthType ToDomain(this ContractAuthType authType) => authType switch
    {
        ContractAuthType.None => DomainAuthType.None,
        ContractAuthType.Token => DomainAuthType.Token,
        _ => throw new ArgumentOutOfRangeException(nameof(authType), authType, null),
    };

    /// <summary>The engine's error kind in snake case (authentication_failed), the contract's stable form.</summary>
    public static string ToContract(this SourceErrorKind kind) => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString());
}
