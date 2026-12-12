// Builds: aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Build = Schemas["BuildRunResponse"]
export type BuildDetail = Schemas["BuildRunDetailResponse"]
export type BuildPage = Schemas["PagedResponseOfBuildRunResponse"]
export type BuildListQuery = NonNullable<operations["GetBuilds"]["parameters"]["query"]>
export type StartBuildRequest = Schemas["StartBuildRequest"]
export type BuildOptions = Schemas["BuildOptionsResponse"]
export type BuildSourceKind = Schemas["BuildSourceKind"]
