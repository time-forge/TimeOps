// Application health (any kind): aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type AppHealthRecord = Schemas["AppHealthResponse"]
export type AppHealthState = Schemas["AppHealthState"]
export type AppHealthKind = Schemas["AppHealthKind"]
export type AppHealthQuery = NonNullable<operations["GetAppHealth"]["parameters"]["query"]>
