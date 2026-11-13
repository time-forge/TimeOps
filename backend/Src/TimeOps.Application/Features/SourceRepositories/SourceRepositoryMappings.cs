using System.Text.Json;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Sources;

namespace TimeOps.Application.Features.SourceRepositories;

public static class SourceRepositoryMappings
{
    /// <param name="credentialName">Name of its credential (null when public).</param>
    public static SourceRepositoryResponse ToResponse(this SourceRepository repository, string? credentialName) =>
        new(repository.Id, repository.Name, repository.Url, repository.Description, repository.CredentialId, credentialName,
            repository.LastTestedAt, repository.LastTestOk, repository.LastTestMessage, repository.LastTestSha,
            repository.CreatedAt, repository.CreatedBy, repository.UpdatedAt, repository.UpdatedBy);

    /// <summary>The engine's error kind in snake case (authentication_failed), the contract's stable form.</summary>
    public static string ToContract(this SourceErrorKind kind) => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString());
}
