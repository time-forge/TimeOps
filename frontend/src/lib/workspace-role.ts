import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"

/** The system roles of a workspace (TimeOps.Domains WorkspaceRoles); system admins add others, shown by their name. */
export const WORKSPACE_ADMIN_ROLE = "admin"
export const WORKSPACE_USER_ROLE = "user"

const SYSTEM_ROLE_LABELS: Record<string, string> = {
  [SYSTEM_ADMIN_ROLE]: "System admin",
  [WORKSPACE_ADMIN_ROLE]: "Admin",
  [WORKSPACE_USER_ROLE]: "User",
}

export const roleLabel = (role: string) =>
  Object.hasOwn(SYSTEM_ROLE_LABELS, role) ? SYSTEM_ROLE_LABELS[role] : role
