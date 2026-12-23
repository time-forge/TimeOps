// The running TimeOps (GET /api/v1/system): aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type SystemInfo = Schemas["SystemInfoResponse"]
export type VersionInfo = Schemas["VersionInfo"]
