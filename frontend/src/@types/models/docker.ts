// Docker hosts, Docker applications and their runs: aliases of the Api's OpenAPI types (pnpm gen:api).
import type { components, operations } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type DockerHost = Schemas["DockerHostResponse"]
export type CreateDockerHostRequest = Schemas["CreateDockerHostRequest"]

export type DockerApp = Schemas["DockerAppResponse"]
export type DockerAppSummary = Schemas["DockerAppSummaryResponse"]
export type DockerAppPage = Schemas["PagedResponseOfDockerAppSummaryResponse"]
export type DockerAppListQuery = NonNullable<operations["GetDockerApps"]["parameters"]["query"]>
export type DockerContainer = Schemas["DockerContainerResponse"]
export type DockerAppStats = Schemas["DockerAppStatsResponse"]
export type DockerContainerStats = Schemas["DockerContainerStatsResponse"]
export type DockerPort = Schemas["DockerPortResponse"]
export type DockerConnection = Schemas["DockerConnectionResponse"]
export type DockerLastRun = Schemas["DockerLastRunResponse"]
export type DockerContainerLog = Schemas["DockerContainerLogResponse"]
export type DockerVolumeList = Schemas["DockerVolumeListResponse"]
export type DockerVolume = Schemas["DockerVolumeResponse"]
export type DockerBindMount = Schemas["DockerBindMountResponse"]
export type DockerManagedBy = Schemas["DockerManagedBy"]
export type DockerHostContainer = Schemas["DockerHostContainerResponse"]
export type DockerHostContainerList = Schemas["DockerHostContainerListResponse"]
export type DockerContainerDetail = Schemas["DockerContainerDetailResponse"]
export type DockerContainerMount = Schemas["DockerContainerMountResponse"]
export type DockerHostNetwork = Schemas["DockerHostNetworkResponse"]
export type DockerHostNetworkList = Schemas["DockerHostNetworkListResponse"]
export type DockerAddressPools = Schemas["DockerAddressPoolsResponse"]
export type DockerNetworkPrune = Schemas["DockerNetworkPruneResponse"]
export type DockerHostOverview = Schemas["DockerHostOverviewResponse"]
export type DockerUsage = Schemas["DockerUsageResponse"]
export type DockerBuildCachePrune = Schemas["DockerBuildCachePruneResponse"]
export type DockerContainerAction = Schemas["DockerContainerAction"]
export type DockerImage = Schemas["DockerImageResponse"]
export type DockerImageList = Schemas["DockerImageListResponse"]
export type DockerImagePrune = Schemas["DockerImagePruneResponse"]
export type DockerImageDetail = Schemas["DockerImageDetailResponse"]
export type DockerContainerLogQuery = NonNullable<
  operations["GetDockerContainerLogs"]["parameters"]["query"]
>
export type CreateDockerAppRequest = Schemas["CreateDockerAppRequest"]
export type UpdateDockerAppRequest = Schemas["UpdateDockerAppRequest"]

export type DockerAppRun = Schemas["DockerAppRunResponse"]
export type DockerAppRunPage = Schemas["PagedResponseOfDockerAppRunResponse"]
export type DockerAppRunListQuery = NonNullable<
  operations["GetDockerAppRuns"]["parameters"]["query"]
>
export type DockerAppRunDetail = Schemas["DockerAppRunDetailResponse"]
export type DockerPlannedChange = Schemas["DockerPlannedChangeResponse"]
export type DockerPlannedAction = Schemas["DockerPlannedAction"]
export type DockerAppRunMode = Schemas["DockerAppRunMode"]
export type StartDockerAppRunRequest = Schemas["StartDockerAppRunRequest"]

export type DockerTemplate = Schemas["DockerTemplateResponse"]
export type DockerTemplateValue = Schemas["DockerTemplateValueResponse"]
export type DockerTemplateInput = Schemas["DockerTemplateInputResponse"]

export type DockerDomain = Schemas["DockerDomainResponse"]
export type DockerDomainList = Schemas["DockerDomainListResponse"]
export type SaveDockerDomainRequest = Schemas["SaveDockerDomainRequest"]
export type DomainRouteStatus = Schemas["DomainRouteStatus"]
export type DomainDnsStatus = Schemas["DomainDnsStatus"]
export type DomainCertStatus = Schemas["DomainCertStatus"]
export type DnsEntries = Schemas["DnsEntriesResponse"]
export type DnsRecord = Schemas["DnsRecordResponse"]

export type DockerProxy = Schemas["DockerProxyResponse"]
export type DockerProxyState = Schemas["DockerProxyStateResponse"]
export type DockerProxyStatus = Schemas["DockerProxyStatus"]
export type DockerProxyInstall = Schemas["DockerProxyInstallResponse"]
export type InstallDockerProxyRequest = Schemas["InstallDockerProxyRequest"]
export type DockerProxyCa = Schemas["DockerProxyCaResponse"]
export type SetDockerProxyCaRequest = Schemas["SetDockerProxyCaRequest"]
export type SetDockerHostAddressesRequest = Schemas["SetDockerHostAddressesRequest"]

// Settings → Instance domain: a domain for TimeOps itself through a Docker host's proxy.
export type InstanceDomain = Schemas["InstanceDomainResponse"]
export type InstanceDomainTarget = Schemas["InstanceDomainTargetResponse"]
export type InstanceDomainTargetKind = Schemas["InstanceDomainTargetKind"]
export type SetInstanceDomainRequest = Schemas["SetInstanceDomainRequest"]
export type DockerResourceLimits = Schemas["DockerResourceLimits"]
