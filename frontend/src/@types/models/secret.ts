// Workspace secret types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type WorkspaceSecret = Schemas["WorkspaceSecretResponse"]
export type SecretUsage = Schemas["SecretUsageResponse"]
export type CreateSecretRequest = Schemas["CreateSecretRequest"]
export type UpdateSecretRequest = Schemas["UpdateSecretRequest"]
export type ApplySecretRequest = Schemas["ApplySecretRequest"]
export type SecretApplyResult = Schemas["SecretApplyResultResponse"]
export type ApplyItemStatus = Schemas["ApplyItemStatus"]

export type VariableGroup = Schemas["VariableGroupResponse"]
export type VariableGroupScope = Schemas["VariableGroupScopeResponse"]
export type VariableGroupScopeRequest = Schemas["VariableGroupScopeRequest"]
export type CreateVariableGroupRequest = Schemas["CreateVariableGroupRequest"]
export type UpdateVariableGroupRequest = Schemas["UpdateVariableGroupRequest"]
export type AppVariableGroup = Schemas["AppVariableGroupResponse"]
