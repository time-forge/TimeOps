// Monitoring types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type MonitoringOverview = Schemas["MonitoringOverviewResponse"]
export type MonitoringServer = Schemas["MonitoringServerResponse"]
export type MonitoringCluster = Schemas["MonitoringClusterResponse"]
export type MonitoringApplication = Schemas["MonitoringApplicationResponse"]
export type MonitoringIssue = Schemas["MonitoringIssueResponse"]
export type MonitoringHealth = Schemas["MonitoringHealth"]
