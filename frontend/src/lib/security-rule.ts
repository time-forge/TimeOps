// Labels, limits and the summary of security rules (docs/api/security-rules.md).
import type {
  SecurityRule,
  SecurityRuleAction,
  SecurityRuleCondition,
  SecurityRuleField,
  SecurityRuleKind,
  SecurityRuleOperator,
} from "@/@types/models"

/** The Api's limits (TimeOps.Security RuleLimits); the Api checks them again. `rules`: of each kind. */
export const RULE_LIMITS = {
  rules: 50,
  name: 100,
  groups: 5,
  conditionsPerGroup: 5,
  minRequests: 5,
  maxRequests: 10_000,
  minPeriodSeconds: 10,
  maxPeriodSeconds: 3600,
} as const

/** The form's operators: the Api's, with `in` / `not_in` of one value as "equals" / "does not equal". */
export type RuleFormOperator = SecurityRuleOperator | "equals" | "not_equals"

export const RULE_FIELDS: {
  value: SecurityRuleField
  label: string
  operators: RuleFormOperator[]
}[] = [
  {
    value: "path",
    label: "Path",
    operators: [
      "wildcard",
      "equals",
      "not_equals",
      "starts_with",
      "not_starts_with",
      "in",
      "not_in",
    ],
  },
  { value: "method", label: "Method", operators: ["equals", "not_equals", "in", "not_in"] },
  { value: "client_ip", label: "Client IP", operators: ["in", "not_in", "equals", "not_equals"] },
]

export const ruleField = (field: SecurityRuleField) =>
  RULE_FIELDS.find((f) => f.value === field) ?? RULE_FIELDS[0]

export const OPERATOR_LABELS: Record<RuleFormOperator, string> = {
  wildcard: "wildcard",
  equals: "equals",
  not_equals: "does not equal",
  starts_with: "starts with",
  not_starts_with: "does not start with",
  in: "is in",
  not_in: "is not in",
}

export const takesOneValue = (operator: RuleFormOperator) =>
  operator === "equals" || operator === "not_equals"

/** How the form and the list name a stored condition. A network holds many addresses: "is in". */
export const toFormOperator = ({
  field,
  operator,
  values,
}: SecurityRuleCondition): RuleFormOperator => {
  const isOne = values.length === 1 && !(field === "client_ip" && values[0].includes("/"))
  if (isOne && operator === "in") return "equals"
  if (isOne && operator === "not_in") return "not_equals"
  return operator
}

export const toApiOperator = (operator: RuleFormOperator): SecurityRuleOperator =>
  operator === "equals" ? "in" : operator === "not_equals" ? "not_in" : operator

/** Under the value, so it stays while typing. Null: the choices say it themselves. */
export const valueHint = (field: SecurityRuleField, operator: RuleFormOperator) => {
  if (field === "method") return null
  const one = takesOneValue(operator)
  if (field === "client_ip")
    return one ? "e.g. 203.0.113.7" : "e.g. 203.0.113.7, 10.0.0.0/8 (addresses and networks)"
  if (operator === "wildcard")
    return "e.g. /api/v1/workspaces/*/builds. * is one segment; at the end (/api/*) everything below."
  if (operator === "starts_with" || operator === "not_starts_with")
    return "e.g. /api/v1/auth, with everything below it"
  return one ? "e.g. /api/v1/auth/tokens" : "e.g. /api/v1/auth/tokens, /api/v1/auth/password"
}

export const HTTP_METHODS = [
  "GET",
  "POST",
  "PUT",
  "PATCH",
  "DELETE",
  "HEAD",
  "OPTIONS",
  "CONNECT",
  "TRACE",
]

type RuleActionChoice = { value: SecurityRuleAction; label: string; description: string }
const ruleActions = (block: string): RuleActionChoice[] => [
  {
    value: "log",
    label: "Log only",
    description: "Nobody is refused. Check the log, then switch to Block.",
  },
  { value: "block", label: "Block now", description: block },
]

/** What differs between the kinds. The first field is the one a new condition starts with. */
export const RULE_KINDS: Record<
  SecurityRuleKind,
  {
    title: string
    newTitle: string
    description: string
    formDescription: string
    fields: SecurityRuleField[]
    actions: RuleActionChoice[]
    deleteDescription: string
  }
> = {
  custom: {
    title: "Custom rules",
    newTitle: "New custom rule",
    description:
      "Decide who may reach TimeOps, for example only your office and VPN. Applications you deploy are not affected.",
    formDescription:
      "Block requests by address, path or method. A saved rule applies at once, to everyone.",
    fields: ["client_ip", "path", "method"],
    actions: ruleActions("Matching requests get 403 as soon as you save."),
    deleteDescription:
      "The requests it blocked pass again at once. To stop it for a while, switch it off instead.",
  },
  rate_limit: {
    title: "Rate limit rules",
    newTitle: "New rate limit rule",
    description:
      "Limit how many requests one client may send to TimeOps. Applications you deploy are not affected.",
    formDescription:
      "Protect TimeOps from clients that send too many requests. A saved rule applies at once.",
    fields: ["path", "method"],
    actions: ruleActions("Requests over the limit get 429 as soon as you save."),
    deleteDescription:
      "The requests it limited pass again at once. To stop it for a while, switch it off instead.",
  },
}

/** An allowlist: whoever is not named is meant. */
export const namesWhoMayComeIn = (groups: readonly SecurityRuleCondition[][]) =>
  groups.some((group) => group.some((c) => c.field === "client_ip" && c.operator === "not_in"))

export const PERIOD_UNITS = [
  { seconds: 1, label: "second" },
  { seconds: 60, label: "minute" },
  { seconds: 3600, label: "hour" },
]

/** In the largest unit that divides it: 120 → 2 minutes, 90 → 90 seconds. */
export const splitPeriod = (seconds: number) => {
  const unit = [...PERIOD_UNITS].reverse().find((u) => seconds % u.seconds === 0) ?? PERIOD_UNITS[0]
  return { count: seconds / unit.seconds, unit }
}

const periodLabel = (seconds: number) => {
  const { count, unit } = splitPeriod(seconds)
  return `${count} ${unit.label}${count === 1 ? "" : "s"}`
}

/** Several values in one input, separated by commas. */
export const splitValues = (text: string) =>
  text
    .split(",")
    .map((value) => value.trim())
    .filter(Boolean)

export const joinValues = (values: readonly string[]) => values.join(", ")

const describeCondition = (condition: SecurityRuleCondition) =>
  `${ruleField(condition.field).label} ${OPERATOR_LABELS[toFormOperator(condition)]} ${condition.values.join(" or ") || "…"}`

/** One line per group: the rule matches when any line does. */
export const describeGroups = (groups: readonly SecurityRuleCondition[][]) =>
  groups.map((group) => group.map(describeCondition).join(" and "))

/** `20 requests per minute`, `60 requests per 5 minutes`. */
export const describeLimit = (limit: SecurityRule["rateLimit"]) =>
  limit
    ? `${limit.permitLimit.toLocaleString("en-US")} requests per ${periodLabel(limit.windowSeconds).replace(/^1 /, "")}`
    : ""

/** What opening a page sends: the page itself, the session, the data, and what repairs a rule. */
const UI_REQUESTS = [
  { method: "GET", path: "/" },
  { method: "GET", path: "/settings" },
  { method: "GET", path: "/api/v1/auth/me" },
  { method: "GET", path: "/api/v1/workspaces" },
  { method: "GET", path: "/api/v1/security-rules" },
]

/** Compared as the Api does: case and a trailing slash do not matter, `starts_with` ends on a segment. */
const normalizePath = (path: string) => path.toLowerCase().replace(/\/+$/, "")

const isAtOrBelow = (path: string, root: string) => path === root || path.startsWith(`${root}/`)

/** `*` is one whole segment, at the end the path before it and everything below. */
const matchesWildcard = (path: string, pattern: string) => {
  const segments = pattern.split("/")
  const andBelow = segments.at(-1) === "*"
  if (andBelow) segments.pop()
  const actual = path.split("/")
  return (
    (andBelow ? actual.length >= segments.length : actual.length === segments.length) &&
    segments.every((segment, i) => (segment === "*" ? actual[i] !== "" : segment === actual[i]))
  )
}

const matchesPath = (operator: SecurityRuleOperator, path: string, value: string) => {
  if (operator === "wildcard") return matchesWildcard(path, value)
  if (operator === "starts_with" || operator === "not_starts_with") return isAtOrBelow(path, value)
  return path === value
}

const mayMatch = (
  { field, operator, values }: SecurityRuleCondition,
  request: (typeof UI_REQUESTS)[number]
) => {
  if (field === "client_ip") return true // the page cannot tell whom the addresses mean
  const found =
    field === "method"
      ? values.some((value) => value.toUpperCase() === request.method)
      : values.some((value) =>
          matchesPath(operator, normalizePath(request.path), normalizePath(value))
        )
  return operator === "not_in" || operator === "not_starts_with" ? !found : found
}

/** True when the rule also counts the requests of TimeOps' own pages: a low limit would lock people out. */
export const countsUiRequests = (groups: readonly SecurityRuleCondition[][]) =>
  UI_REQUESTS.some((request) =>
    groups.some(
      (group) => group.length > 0 && group.every((c) => c.values.length > 0 && mayMatch(c, request))
    )
  )

/** Switching the sign-in limit off, or to Log only, leaves one protection: say so first. */
export const SYSTEM_RULE_OFF_WARNING =
  "This rule protects the sign-in from password guessing. Without it, only the lockout per account is left, and one client can try many accounts."

/** The rule as a request, to change one thing of it. */
export const toUpdateRequest = (rule: SecurityRule) => ({
  name: rule.name,
  action: rule.action,
  enabled: rule.enabled,
  conditions: rule.conditions,
  rateLimit: rule.rateLimit,
  changeToken: rule.changeToken,
})
