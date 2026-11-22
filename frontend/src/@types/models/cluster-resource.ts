// Cluster resource types come from the Api's OpenAPI document (pnpm gen:api); these are readable aliases only.
import type { components } from "@/@types/api.gen"

type Schemas = components["schemas"]

export type ResourceMeta = Schemas["ResourceMeta"]
export type NodeSummary = Schemas["NodeSummary"]
export type NamespaceSummary = Schemas["NamespaceSummary"]
export type EventSummary = Schemas["EventSummary"]
export type PodSummary = Schemas["PodSummary"]
export type PodContainer = Schemas["PodContainerSummary"]
export type ContainerState = Schemas["ContainerState"]
export type DeploymentSummary = Schemas["DeploymentSummary"]
export type StatefulSetSummary = Schemas["StatefulSetSummary"]
export type DaemonSetSummary = Schemas["DaemonSetSummary"]
export type JobSummary = Schemas["JobSummary"]
export type ServiceSummary = Schemas["ServiceSummary"]
export type IngressSummary = Schemas["IngressSummary"]
export type ConfigMapSummary = Schemas["ConfigMapSummary"]
export type SecretSummary = Schemas["SecretSummary"]
export type PvcSummary = Schemas["PvcSummary"]
export type ResourceYaml = Schemas["ResourceYamlResponse"]
export type ReplaceResourceRequest = Schemas["ReplaceResourceRequest"]
export type PodLog = Schemas["PodLogResponse"]
export type ResourceDetail = Schemas["ResourceDetailResponse"]
export type SecretData = Schemas["SecretDataResponse"]
export type SecretValue = Schemas["SecretValueResponse"]
export type UpdateSecretDataRequest = Schemas["UpdateSecretDataRequest"]
export type ConfigMapData = Schemas["ConfigMapDataResponse"]
export type ConfigMapValue = Schemas["ConfigMapValueResponse"]
export type UpdateConfigMapDataRequest = Schemas["UpdateConfigMapDataRequest"]

/** Summary type per catalog slug (the URL segment under /clusters/$clusterId and the Api's /resources/{kind}). */
export type ResourceSummaries = {
  nodes: NodeSummary
  namespaces: NamespaceSummary
  events: EventSummary
  deployments: DeploymentSummary
  pods: PodSummary
  statefulsets: StatefulSetSummary
  daemonsets: DaemonSetSummary
  jobs: JobSummary
  services: ServiceSummary
  ingresses: IngressSummary
  configmaps: ConfigMapSummary
  secrets: SecretSummary
  pvcs: PvcSummary
}

export type ResourceKind = keyof ResourceSummaries

/**
 * Every slug of the Api's catalog: the list kinds plus kinds shown only as an object (detail, YAML), e.g. a ReplicaSet
 * opened from an application's tree.
 */
export type CatalogKind = ResourceKind | "replicasets"

/** Every summary has `meta`. */
export type ResourceSummary = ResourceSummaries[ResourceKind]

export type ResourceList<K extends ResourceKind> = {
  items: ResourceSummaries[K][]
  truncated: boolean
  metricsAvailable: boolean
}

export type PodLogQuery = {
  container?: string
  tailLines?: number
  previous?: boolean
  timestamps?: boolean
}
