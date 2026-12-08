// Overview types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Overview = Schemas["OverviewResponse"]
export type OverviewRun = Schemas["OverviewRunResponse"]
export type OverviewRunKind = Schemas["OverviewRunKind"]
export type OverviewDockerHost = Schemas["OverviewDockerHostResponse"]
export type OverviewCluster = Schemas["OverviewClusterResponse"]
