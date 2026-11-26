// Access token types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type ApiToken = Schemas["ApiTokenResponse"]
export type ApiTokenStatus = Schemas["ApiTokenStatus"]
export type CreateApiTokenRequest = Schemas["CreateApiTokenRequest"]
export type CreatedApiToken = Schemas["CreatedApiTokenResponse"]
