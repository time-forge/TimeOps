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
export type DockerPort = Schemas["DockerPortResponse"]
export type DockerConnection = Schemas["DockerConnectionResponse"]
export type DockerLastRun = Schemas["DockerLastRunResponse"]
export type DockerContainerLog = Schemas["DockerContainerLogResponse"]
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
