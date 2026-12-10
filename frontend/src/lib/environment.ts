// Environment rules, mirrored from the Api (TimeOps.Domains AppEnvironment, docs/api/environments.md).
import type { EnvironmentRuleMode, EnvironmentRuleTarget } from "@/@types/models"

export const ENVIRONMENT_NAME_MAX = 100
export const ENVIRONMENT_DESCRIPTION_MAX = 500
export const ENVIRONMENT_RULES_MAX = 50

export const RULE_MODES: { value: EnvironmentRuleMode; label: string; hint: string }[] = [
  {
    value: "default",
    label: "Default",
    hint: "New applications there start with this environment",
  },
  { value: "only", label: "Only", hint: "Applications there must use this environment" },
]

/** Select value for "no environment" / "any environment" (Base UI items need a string). */
export const NO_ENVIRONMENT = "__none__"

/** Select value of "New environment…" in an application's Environment field (opens the dialog). */
export const NEW_ENVIRONMENT = "__new__"

/** `*`: any namespace; the only pattern of a Docker host rule. */
export const ANY_PLACE = "*"

/** Select value of a rule's place: target and id, "any" for any cluster / Docker host. */
export const placeValue = (target: EnvironmentRuleTarget, id: string | null | undefined) =>
  `${target}:${id ?? "any"}`

export const readPlace = (value: string): { target: EnvironmentRuleTarget; id: string | null } => {
  const [target, id] = value.split(":") as [EnvironmentRuleTarget, string]
  return { target, id: id === "any" ? null : id }
}
