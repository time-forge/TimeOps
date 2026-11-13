// Credential types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Credential = Schemas["CredentialResponse"]
export type CredentialKind = Schemas["CredentialKind"]
export type CredentialUsage = Schemas["CredentialUsageResponse"]
export type CreateCredentialRequest = Schemas["CreateCredentialRequest"]
export type UpdateCredentialRequest = Schemas["UpdateCredentialRequest"]
