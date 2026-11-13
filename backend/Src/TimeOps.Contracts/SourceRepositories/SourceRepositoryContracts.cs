namespace TimeOps.Contracts.SourceRepositories;

/// <summary>How TimeOps authenticates to the repository. SSH keys and GitHub App come later.</summary>
public enum SourceAuthType
{
    /// <summary>Public repository.</summary>
    None,

    /// <summary>HTTPS username + token (GitHub PAT, GitLab access token, Bitbucket access token, Azure DevOps PAT).</summary>
    Token,
}

/// <param name="Name">Lowercase letters, digits and '-', starting and ending with a letter or digit (≤ 63); never changes.</param>
/// <param name="Url">HTTPS clone URL, e.g. https://github.com/org/repo.git (no credentials in it).</param>
/// <param name="Username">Token auth only; empty = the host's default (x-access-token for GitHub, oauth2 for GitLab, x-token-auth for Bitbucket).</param>
/// <param name="Token">Required for token auth. Never returned.</param>
public sealed record CreateSourceRepositoryRequest(string Name, string Url, string? Description, SourceAuthType AuthType, string? Username,
    string? Token);

/// <param name="Token">Null keeps the stored token; a value replaces it. <see cref="SourceAuthType.None"/> clears it.</param>
public sealed record UpdateSourceRepositoryRequest(string Url, string? Description, SourceAuthType AuthType, string? Username, string? Token);

/// <summary>Tests a saved repository with its stored credentials.</summary>
/// <param name="Revision">Branch, tag or full SHA to resolve; null = HEAD (the default branch).</param>
public sealed record TestSourceRepositoryRequest(string? Revision);

/// <summary>Tests an unsaved form (nothing is stored). On edit, pass <see cref="RepositoryId"/> and leave the token empty to use the stored one.</summary>
public sealed record TestSourceConnectionRequest(string Url, SourceAuthType AuthType, string? Username, string? Token, string? Revision,
    Guid? RepositoryId);

/// <summary>Why a test failed (snake case of the engine's error kind), e.g. authentication_failed, repository_not_found, unreachable.</summary>
/// <param name="Message">Git's message with credentials masked.</param>
public sealed record SourceTestError(string Kind, string Message);

/// <param name="Ok">True when the revision resolved.</param>
/// <param name="Sha">The commit the revision points to.</param>
/// <param name="Ref">The branch or tag it resolved through (refs/heads/main), null for a SHA.</param>
public sealed record SourceTestResponse(bool Ok, string? Sha, string? Ref, SourceTestError? Error, DateTime TestedAt);

/// <param name="HasToken">A token is stored (never returned).</param>
/// <param name="LastTestOk">Null when never tested since the connection last changed.</param>
public sealed record SourceRepositoryResponse(
    Guid Id,
    string Name,
    string Url,
    string? Description,
    SourceAuthType AuthType,
    string? Username,
    bool HasToken,
    DateTime? LastTestedAt,
    bool? LastTestOk,
    string? LastTestMessage,
    string? LastTestSha,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy);
