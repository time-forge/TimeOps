/** The fixed roles in a workspace (TimeOps.Domains WorkspaceRoles); a system admin is an admin in every one. */
export const WORKSPACE_ADMIN_ROLE = "admin"
export const WORKSPACE_USER_ROLE = "user"

export const WORKSPACE_ROLES: { value: string; label: string; description: string }[] = [
  {
    value: WORKSPACE_USER_ROLE,
    label: "User",
    description: "Works in the workspace without administering it.",
  },
  { value: WORKSPACE_ADMIN_ROLE, label: "Admin", description: "Administers the workspace." },
]

export const workspaceRoleLabel = (role: string) =>
  WORKSPACE_ROLES.find((r) => r.value === role)?.label ?? role
