// Role permission types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type RolePermissions = Schemas["RolePermissionsResponse"]
export type UpdateRolePermissionsRequest = Schemas["UpdateRolePermissionsRequest"]
