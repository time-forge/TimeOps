// Role types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Role = Schemas["RoleResponse"]
export type CreateRoleRequest = Schemas["CreateRoleRequest"]
export type UpdateRoleRequest = Schemas["UpdateRoleRequest"]
export type RolePermissions = Schemas["RolePermissionsResponse"]
export type UpdateRolePermissionsRequest = Schemas["UpdateRolePermissionsRequest"]
