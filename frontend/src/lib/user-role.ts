import type { UpdateUserRolesRequest, User } from "@/@types/models"
import { WORKSPACE_ROLES, WORKSPACE_USER_ROLE } from "@/lib/workspace-role"

/** Form only: the Api takes a system admin as a flag, because that role is not tied to a workspace. */
export const SYSTEM_ADMIN_OPTION = "system-admin"

export const USER_ROLE_OPTIONS = [
  ...WORKSPACE_ROLES,
  {
    value: SYSTEM_ADMIN_OPTION,
    label: "System admin",
    description: "Admin in every workspace; also manages users and the installation.",
  },
]

/** What the role fields edit: one role, for the ticked workspaces unless it is System admin. */
export type UserRoleChoice = { role: string; workspaceIds: string[] }

export const NEW_USER_ROLE: UserRoleChoice = { role: WORKSPACE_USER_ROLE, workspaceIds: [] }

/** The Api allows a different role in each workspace; the form sets one for all of them. */
export const hasMixedRoles = (user: User) => new Set(user.workspaces.map((w) => w.role)).size > 1

/** Mixed roles start at the least one, so saving without looking never gives more access. */
export const roleChoiceOf = (user: User): UserRoleChoice => ({
  role: user.isSystemAdmin
    ? SYSTEM_ADMIN_OPTION
    : hasMixedRoles(user)
      ? WORKSPACE_USER_ROLE
      : (user.workspaces[0]?.role ?? WORKSPACE_USER_ROLE),
  workspaceIds: user.workspaces.map((w) => w.workspaceId),
})

/** The request for a choice, or null when a workspace still has to be ticked. The only workspace needs no tick. */
export function toRolesRequest(
  { role, workspaceIds }: UserRoleChoice,
  allWorkspaceIds: string[]
): UpdateUserRolesRequest | null {
  if (role === SYSTEM_ADMIN_OPTION) return { isSystemAdmin: true, workspaces: [] }
  const ids = allWorkspaceIds.length === 1 ? allWorkspaceIds : workspaceIds
  if (ids.length === 0) return null
  return { isSystemAdmin: false, workspaces: ids.map((workspaceId) => ({ workspaceId, role })) }
}
