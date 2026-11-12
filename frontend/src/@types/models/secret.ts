// Workspace secret types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type WorkspaceSecret = Schemas["WorkspaceSecretResponse"]
export type SecretUsage = Schemas["SecretUsageResponse"]
export type CreateSecretRequest = Schemas["CreateSecretRequest"]
export type UpdateSecretRequest = Schemas["UpdateSecretRequest"]
export type ApplySecretRequest = Schemas["ApplySecretRequest"]
export type SecretApplyResult = Schemas["SecretApplyResultResponse"]
export type SecretApplyItemStatus = Schemas["SecretApplyItemStatus"]

export type SecretGroup = Schemas["SecretGroupResponse"]
export type SecretGroupScope = Schemas["SecretGroupScopeResponse"]
export type SecretGroupScopeRequest = Schemas["SecretGroupScopeRequest"]
export type CreateSecretGroupRequest = Schemas["CreateSecretGroupRequest"]
export type UpdateSecretGroupRequest = Schemas["UpdateSecretGroupRequest"]
export type AppSecretGroup = Schemas["AppSecretGroupResponse"]
