// Audit types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type AuditEvent = Schemas["AuditEventResponse"]
export type AuditEventPage = Schemas["AuditEventPageResponse"]
export type AuditEventQuery = NonNullable<operations["GetAuditEvents"]["parameters"]["query"]>
