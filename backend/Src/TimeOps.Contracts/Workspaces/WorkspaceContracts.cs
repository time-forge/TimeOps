namespace TimeOps.Contracts.Workspaces;

public record CreateWorkspaceRequest(string Name, string? Slug, string? Description);

public record UpdateWorkspaceRequest(string Name, string Slug, string? Description);

public record WorkspaceResponse(
    Guid Id,
    string Name,
    string Slug,
    string? Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt);
