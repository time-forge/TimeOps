// The workspace's Domains page (every runtime): aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type DomainListItem = Schemas["DomainListItemResponse"]
export type DomainPage = Schemas["PagedResponseOfDomainListItemResponse"]
export type DomainListQuery = NonNullable<operations["ListDomains"]["parameters"]["query"]>
