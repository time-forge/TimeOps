// Environment types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Environment = Schemas["EnvironmentResponse"]
export type EnvironmentRuleMode = Schemas["EnvironmentRuleMode"]
export type EnvironmentRuleTarget = Schemas["EnvironmentRuleTarget"]
export type EnvironmentRule = Schemas["EnvironmentRuleResponse"]
export type EnvironmentRuleRequest = Schemas["EnvironmentRuleRequest"]
export type CreateEnvironmentRequest = Schemas["CreateEnvironmentRequest"]
export type UpdateEnvironmentRequest = Schemas["UpdateEnvironmentRequest"]
export type EnvironmentMatch = Schemas["EnvironmentMatchResponse"]
export type AppEnvironment = Schemas["AppEnvironmentResponse"]
