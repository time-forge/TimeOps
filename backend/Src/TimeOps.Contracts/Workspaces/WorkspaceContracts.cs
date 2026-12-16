namespace TimeOps.Contracts.Workspaces;

public record CreateWorkspaceRequest(string Name, string? Slug, string? Description);

public record UpdateWorkspaceRequest(string Name, string Slug, string? Description);

/// <param name="Role">The current user's role here, by name: "admin", "user" or one a system admin added; null without one.</param>
public record WorkspaceResponse(
    Guid Id,
    string Name,
    string Slug,
    string? Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? Role);
