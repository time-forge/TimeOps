// The workspace's Domains page (every runtime): aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type DomainListItem = Schemas["DomainListItemResponse"]
export type DomainPage = Schemas["PagedResponseOfDomainListItemResponse"]
export type DomainListQuery = NonNullable<operations["ListDomains"]["parameters"]["query"]>

// Base domains (wildcard suffixes per Docker host; spec 2026-12-07-base-domains-design).
export type BaseDomain = Schemas["BaseDomainResponse"]
export type BaseDomainList = Schemas["BaseDomainListResponse"]
export type CreateBaseDomainRequest = Schemas["CreateBaseDomainRequest"]
export type UpdateBaseDomainRequest = Schemas["UpdateBaseDomainRequest"]
