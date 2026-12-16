import type { Role, UpdateUserRolesRequest, User } from "@/@types/models"
import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"
import { WORKSPACE_ADMIN_ROLE, WORKSPACE_USER_ROLE, roleLabel } from "@/lib/workspace-role"

/**
 * Form only: the Api takes a system admin as a flag, because that role is not tied to a workspace. The role's own name, so
 * a role someone adds can never be mistaken for it (names are unique).
 */
export const SYSTEM_ADMIN_OPTION = SYSTEM_ADMIN_ROLE

const DESCRIPTIONS: Record<string, string> = {
  [WORKSPACE_USER_ROLE]: "Works in the workspace without administering it.",
  [WORKSPACE_ADMIN_ROLE]: "Administers the workspace.",
  [SYSTEM_ADMIN_OPTION]: "Admin in every workspace; also manages users and the installation.",
}

/** The roles to choose from, the most powerful last: User, the added ones, Admin, System admin. */
export function userRoleOptions(roles: Role[]) {
  const added = roles.filter((r) => !r.isSystem).map((r) => r.name)
  return [WORKSPACE_USER_ROLE, ...added, WORKSPACE_ADMIN_ROLE, SYSTEM_ADMIN_OPTION].map((role) => ({
    value: role,
    label: roleLabel(role),
    description: Object.hasOwn(DESCRIPTIONS, role)
      ? DESCRIPTIONS[role]
      : "Everyone may read; the rest is chosen under Roles.",
  }))
}

/** What the role fields edit: one role ("" = not chosen), for the ticked workspaces unless it is System admin. */
export type UserRoleChoice = { role: string; workspaceIds: string[] }

export const NEW_USER_ROLE: UserRoleChoice = { role: WORKSPACE_USER_ROLE, workspaceIds: [] }

/** The Api allows a different role in each workspace; the form sets one for all of them. */
export const hasMixedRoles = (user: User) => new Set(user.workspaces.map((w) => w.role)).size > 1

/** Mixed roles start with none chosen, so saving without looking never gives more access. */
export const roleChoiceOf = (user: User): UserRoleChoice => ({
  role: user.isSystemAdmin
    ? SYSTEM_ADMIN_OPTION
    : hasMixedRoles(user)
      ? ""
      : (user.workspaces[0]?.role ?? WORKSPACE_USER_ROLE),
  workspaceIds: user.workspaces.map((w) => w.workspaceId),
})

/** The request for a choice, or what is still missing. The only workspace needs no tick. */
export function toRolesRequest(
  { role, workspaceIds }: UserRoleChoice,
  allWorkspaceIds: string[]
): { request: UpdateUserRolesRequest; error?: never } | { request?: never; error: string } {
  if (!role) return { error: "Choose a role." }
  if (role === SYSTEM_ADMIN_OPTION) return { request: { isSystemAdmin: true, workspaces: [] } }
  const ids = allWorkspaceIds.length === 1 ? allWorkspaceIds : workspaceIds
  if (ids.length === 0) return { error: "Choose at least one workspace." }
  return {
    request: {
      isSystemAdmin: false,
      workspaces: ids.map((workspaceId) => ({ workspaceId, role })),
    },
  }
}
