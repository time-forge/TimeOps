// Workspace variable types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type WorkspaceVariable = Schemas["WorkspaceVariableResponse"]
export type VariableUsage = Schemas["VariableUsageResponse"]
export type CreateVariableRequest = Schemas["CreateVariableRequest"]
export type UpdateVariableRequest = Schemas["UpdateVariableRequest"]
export type ApplyVariableRequest = Schemas["ApplyVariableRequest"]
/** A variable a run used, with its value. */
export type AppliedVariable = Schemas["AppliedVariableResponse"]
