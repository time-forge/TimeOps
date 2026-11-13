namespace TimeOps.Contracts.SourceRepositories;

/// <param name="Name">Lowercase letters, digits and '-', starting and ending with a letter or digit (≤ 63); never changes.</param>
/// <param name="Url">HTTPS clone URL, e.g. https://github.com/org/repo.git (no credentials in it).</param>
/// <param name="CredentialId">A library credential of kind token or username_password; null = public repository.</param>
public sealed record CreateSourceRepositoryRequest(string Name, string Url, string? Description, Guid? CredentialId);

public sealed record UpdateSourceRepositoryRequest(string Url, string? Description, Guid? CredentialId);

/// <summary>Tests a saved repository with its credential.</summary>
/// <param name="Revision">Branch, tag or full SHA to resolve; null = HEAD (the default branch).</param>
public sealed record TestSourceRepositoryRequest(string? Revision);

/// <summary>Tests an unsaved form (nothing is stored).</summary>
public sealed record TestSourceConnectionRequest(string Url, Guid? CredentialId, string? Revision);

/// <summary>Why a test failed (snake case of the engine's error kind), e.g. authentication_failed, repository_not_found, unreachable.</summary>
/// <param name="Message">Git's message with credentials masked.</param>
public sealed record SourceTestError(string Kind, string Message);

/// <param name="Ok">True when the revision resolved.</param>
/// <param name="Sha">The commit the revision points to.</param>
/// <param name="Ref">The branch or tag it resolved through (refs/heads/main), null for a SHA.</param>
public sealed record SourceTestResponse(bool Ok, string? Sha, string? Ref, SourceTestError? Error, DateTime TestedAt);

/// <param name="CredentialName">Name of the credential it logs in with; null = public.</param>
/// <param name="LastTestOk">Null when never tested since the connection last changed.</param>
public sealed record SourceRepositoryResponse(
    Guid Id,
    string Name,
    string Url,
    string? Description,
    Guid? CredentialId,
    string? CredentialName,
    DateTime? LastTestedAt,
    bool? LastTestOk,
    string? LastTestMessage,
    string? LastTestSha,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy);
