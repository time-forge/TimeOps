// Access token rules, mirrored from the Api (TimeOps.Domains ApiToken, ApiTokenScopes).
import type { ApiTokenStatus } from "@/@types/models"
import type { Tone } from "@/components/shared/status"

export const API_TOKEN_NAME_MAX = 100
export const API_TOKEN_DEFAULT_EXPIRY_DAYS = 90
export const API_TOKEN_EXPIRY_DAYS = [7, 30, 90, 180, 365] as const

export const API_TOKEN_SCOPE_READ = "mcp:read"
export const API_TOKEN_SCOPE_LOGS = "mcp:logs"

export const API_TOKEN_SCOPES = [
  {
    value: API_TOKEN_SCOPE_READ,
    label: "Read",
    description: "Workspaces, statuses, lists and events.",
  },
  {
    value: API_TOKEN_SCOPE_LOGS,
    label: "Logs",
    description: "Pod and run logs. Log output is sent to your AI provider.",
  },
] as const

export const API_TOKEN_STATUS_TONE: Record<ApiTokenStatus, Tone> = {
  active: "success",
  expired: "warning",
  revoked: "muted",
}

/** The MCP endpoint of this TimeOps (same origin as the UI). */
export const mcpUrl = () => `${window.location.origin}/mcp`

export const claudeCodeCommand = (token: string) =>
  `claude mcp add --transport http timeops ${mcpUrl()} --header "Authorization: Bearer ${token}"`

/** The Api's fixed global role that may see and revoke every user's tokens (TimeOps.Domains Roles.SystemAdmin). */
export const SYSTEM_ADMIN_ROLE = "system admin"

/** The Api's fixed global role for workspace administration (TimeOps.Domains Roles.Admin). */
export const ADMIN_ROLE = "admin"

/** Roles of the Api's `Admin` policy (workspace settings such as Settings → Navigation). */
export const isAdminRole = (roles: readonly string[] | undefined) =>
  roles?.some((role) => role === ADMIN_ROLE || role === SYSTEM_ADMIN_ROLE) ?? false
