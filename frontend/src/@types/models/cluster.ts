// Cluster and application types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type Cluster = Schemas["ClusterResponse"]
export type ClusterStatus = Schemas["ClusterStatus"]
export type ClusterNode = Schemas["ClusterNodeResponse"]
export type CreateClusterFromServerRequest = Schemas["CreateClusterFromServerRequest"]
export type ClusterSource = Schemas["ClusterSource"]
export type ImportClusterRequest = Schemas["ImportClusterRequest"]
export type ReplaceKubeconfigRequest = Schemas["ReplaceKubeconfigRequest"]

export type App = Schemas["AppResponse"]
export type AppSummary = Schemas["AppSummaryResponse"]
export type AppPage = Schemas["PagedResponseOfAppSummaryResponse"]
export type AppListQuery = NonNullable<operations["GetApplications"]["parameters"]["query"]>
export type AppSourceType = Schemas["AppSourceType"]
export type AppHealth = Schemas["AppHealth"]
export type AppResourceTree = Schemas["AppResourceTreeResponse"]
export type AppResourceNode = Schemas["AppResourceNodeResponse"]
export type CreateAppRequest = Schemas["CreateAppRequest"]
export type UpdateAppRequest = Schemas["UpdateAppRequest"]

export type AppRun = Schemas["AppRunResponse"]
export type AppRunPage = Schemas["PagedResponseOfAppRunResponse"]
export type AppRunListQuery = NonNullable<operations["GetApplicationRuns"]["parameters"]["query"]>
export type AppRunDetail = Schemas["AppRunDetailResponse"]
export type AppRunObject = Schemas["AppRunObjectResponse"]
export type AppObjectAction = Schemas["AppObjectAction"]
export type AppRunMode = Schemas["AppRunMode"]
export type StartAppRunRequest = Schemas["StartAppRunRequest"]
