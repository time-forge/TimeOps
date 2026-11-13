// Secret group rules, mirrored from the Api (TimeOps.Domains SecretGroup / NamespacePatterns).

export const SECRET_GROUP_NAME_MAX = 63
export const SECRET_GROUP_DESCRIPTION_MAX = 500
export const SECRET_GROUP_MAX_SCOPES = 50
/** Most groups one application attaches. */
export const APP_MAX_SECRET_GROUPS = 20
export const SECRET_GROUP_NAME = /^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$/
export const SECRET_GROUP_NAME_MESSAGE =
  "Lowercase letters, digits and '-', starting and ending with a letter or digit (e.g. production)."
export const NAMESPACE_PATTERN = /^[a-z0-9*](?:[a-z0-9*-]*[a-z0-9*])?$/
export const NAMESPACE_PATTERN_MESSAGE =
  "A namespace name where '*' matches anything, e.g. *-prd, team-* or *."
/** Select value for "any cluster" (sent as null). */
export const ANY_CLUSTER = "any"

/** The workspace's default group has the workspace's id. */
export const defaultGroupId = (workspaceId: string) => workspaceId

/**
 * The secrets an application can reference with the given groups attached (in order): one per name, from the last
 * group holding it (the Api resolves the same way).
 */
export function resolvedSecrets<T extends { name: string; groupId: string }>(
  secrets: T[],
  groupIds: string[]
): T[] {
  const byName = new Map<string, T>()
  for (const groupId of groupIds)
    for (const secret of secrets) if (secret.groupId === groupId) byName.set(secret.name, secret)
  return [...byName.values()].sort((a, b) => a.name.localeCompare(b.name))
}

/** True when the groups fit the single picker (`[default]` or `[default, one]`); other layouts keep the ordered list. */
export const isSimpleGroupLayout = (ids: string[], workspaceId: string) =>
  (ids.length === 1 || ids.length === 2) && ids[0] === defaultGroupId(workspaceId)
