// User types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type User = Schemas["UserResponse"]
export type CreateUserRequest = Schemas["CreateUserRequest"]
export type UpdateUserRolesRequest = Schemas["UpdateUserRolesRequest"]
