// Server types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type ServerStatus = Schemas["ServerStatus"]
export type AuthMethod = Schemas["AuthMethod"]
export type ConnectionFailure = Schemas["ConnectionFailure"]
export type ServerSummary = Schemas["ServerSummaryResponse"]
export type ServerDetail = Schemas["ServerDetailResponse"]
export type ServerFacts = Schemas["ServerFactsResponse"]
export type ServerMetrics = Schemas["ServerMetricsResponse"]
export type ServerAuth = Schemas["ServerAuth"]
export type TestConnectionRequest = Schemas["TestConnectionRequest"]
export type TestConnectionResponse = Schemas["TestConnectionResponse"]
export type CreateServerRequest = Schemas["CreateServerRequest"]
export type UpdateServerRequest = Schemas["UpdateServerRequest"]
export type UiSettings = Schemas["UiSettingsResponse"]
export type Workspace = Schemas["WorkspaceResponse"]
export type Disk = Schemas["DiskResponse"]
export type DiskPartition = Schemas["PartitionResponse"]
export type Filesystem = Schemas["FilesystemResponse"]
export type WorkspaceSshKey = Schemas["WorkspaceSshKeyResponse"]
