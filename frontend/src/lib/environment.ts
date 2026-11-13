// Environment rules, mirrored from the Api (TimeOps.Domains AppEnvironment, docs/api/environments.md).
import type { EnvironmentRuleMode } from "@/@types/models"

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
