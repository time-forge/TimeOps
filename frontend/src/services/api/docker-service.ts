import type { ApiResponse } from "@/@types/common"
import type {
  CreateDockerAppRequest,
  CreateDockerHostRequest,
  DockerApp,
  DockerAppListQuery,
  DockerAppPage,
  DockerAppRun,
  DockerAppRunDetail,
  DockerAppRunListQuery,
  DockerAppRunPage,
  DockerAppStats,
  DockerContainerLog,
  DockerContainerLogQuery,
  DockerVolumeList,
  DockerContainerAction,
  DockerHostContainerList,
  DockerContainerDetail,
  DockerHostNetworkList,
  DockerNetworkPrune,
  DockerHostOverview,
  DockerBuildCachePrune,
  DockerImageDetail,
  DockerImageList,
  DockerImagePrune,
  DnsEntries,
  DockerDomain,
  DockerDomainList,
  DockerHost,
  DockerProxy,
  DockerProxyCa,
  DockerProxyInstall,
  DockerTemplate,
  DockerTemplateValue,
  InstallDockerProxyRequest,
  RunLogLine,
  SaveDockerDomainRequest,
  SetDockerHostAddressesRequest,
  SetDockerProxyCaRequest,
  StartDockerAppRunRequest,
  UpdateDockerAppRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const hostsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-hosts`
const appsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-apps`
const runsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-app-runs`

export const dockerHostService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<DockerHost[]>>(hostsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateDockerHostRequest) =>
    api
      .post<ApiResponse<DockerHost>>(hostsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Connects over SSH and reads the Docker and compose versions. */
  check: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerHost>>(`${hostsUrl(workspaceId)}/${hostId}/check`)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, hostId: string): Promise<void> => {
    await api.delete(`${hostsUrl(workspaceId)}/${hostId}`)
  },
}

export const dockerAppService = {
  getList: (workspaceId: string, query: DockerAppListQuery) =>
    api
      .get<ApiResponse<DockerAppPage>>(appsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}`)
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateDockerAppRequest) =>
    api
      .post<ApiResponse<DockerApp>>(appsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, appId: string, request: UpdateDockerAppRequest) =>
    api
      .put<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Reads the containers on the host now (SSH). */
  refresh: (workspaceId: string, appId: string) =>
    api
      .post<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}/refresh`)
      .then((res) => unwrapApiResponse(res.data)),
  /** CPU and memory of the app's running containers (SSH; each container cached 15 s by the Api). */
  getStats: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<DockerAppStats>>(`${appsUrl(workspaceId)}/${appId}/stats`)
      .then((res) => unwrapApiResponse(res.data)),
  /** A template secret input stored on the app (audited by the Api). */
  revealTemplateValue: (workspaceId: string, appId: string, input: string) =>
    api
      .post<ApiResponse<DockerTemplateValue>>(
        `${appsUrl(workspaceId)}/${appId}/template-values/${encodeURIComponent(input)}/reveal`
      )
      .then((res) => unwrapApiResponse(res.data)),
  /**
   * `uninstall`: an uninstall run first, awaited (the request lasts until it ends; a failure keeps the app). `forget`:
   * remove it from TimeOps without touching the host. `deleteVolumes`: remove its compose project's volumes first (data
   * is lost); a volume in use keeps the app. `confirmEnvironment`: with `uninstall`, a protected environment's name.
   */
  remove: async (
    workspaceId: string,
    appId: string,
    options: {
      forget: boolean
      uninstall: boolean
      deleteVolumes: boolean
      confirmEnvironment?: string | null
    }
  ): Promise<void> => {
    const { forget, uninstall, deleteVolumes, confirmEnvironment } = options
    await api.delete(`${appsUrl(workspaceId)}/${appId}`, {
      params: {
        ...(forget ? { forget } : {}),
        ...(uninstall ? { uninstall } : {}),
        ...(deleteVolumes ? { deleteVolumes } : {}),
        ...(uninstall && confirmEnvironment ? { confirmEnvironment } : {}),
      },
    })
  },

  /** Starts, stops or restarts the app's containers (dependency order); answers the app read again. */
  control: (workspaceId: string, appId: string, action: DockerContainerAction) =>
    api
      .post<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}/${action}`)
      .then((res) => unwrapApiResponse(res.data)),
}

export const dockerAppRunService = {
  start: (workspaceId: string, appId: string, request: StartDockerAppRunRequest) =>
    api
      .post<ApiResponse<DockerAppRun>>(`${appsUrl(workspaceId)}/${appId}/runs`, request)
      .then((res) => unwrapApiResponse(res.data)),
  getList: (workspaceId: string, query: DockerAppRunListQuery) =>
    api
      .get<ApiResponse<DockerAppRunPage>>(runsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<DockerAppRunDetail>>(`${runsUrl(workspaceId)}/${runId}`)
      .then((res) => unwrapApiResponse(res.data)),
  getLogs: (workspaceId: string, runId: string, afterSeq: number) =>
    api
      .get<ApiResponse<RunLogLine[]>>(`${runsUrl(workspaceId)}/${runId}/logs`, {
        params: { afterSeq },
      })
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<DockerAppRun>>(`${runsUrl(workspaceId)}/${runId}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
}

/** Containers of a Docker host (any container of the daemon), by name or id. */
export const dockerContainerService = {
  getLogs: (
    workspaceId: string,
    hostId: string,
    container: string,
    query: DockerContainerLogQuery
  ) =>
    api
      .get<ApiResponse<DockerContainerLog>>(
        `${hostsUrl(workspaceId)}/${hostId}/containers/${encodeURIComponent(container)}/logs`,
        { params: query }
      )
      .then((res) => unwrapApiResponse(res.data)),
}

/** Volumes of a Docker host: a compose project's, or every volume (no project); read from the daemon on demand. */
export const dockerVolumeService = {
  getList: (workspaceId: string, hostId: string, project: string | undefined, sizes: boolean) =>
    api
      .get<ApiResponse<DockerVolumeList>>(`${hostsUrl(workspaceId)}/${hostId}/volumes`, {
        params: { ...(project ? { project } : {}), ...(sizes ? { sizes } : {}) },
      })
      .then((res) => unwrapApiResponse(res.data)),

  remove: (workspaceId: string, hostId: string, name: string) =>
    api.delete(`${hostsUrl(workspaceId)}/${hostId}/volumes/${encodeURIComponent(name)}`),
}

/** Every container of a Docker host: list, one in detail, start / stop / restart (in the order given), delete. */
export const dockerHostContainerService = {
  getList: (workspaceId: string, hostId: string) =>
    api
      .get<ApiResponse<DockerHostContainerList>>(`${hostsUrl(workspaceId)}/${hostId}/containers`)
      .then((res) => unwrapApiResponse(res.data)),

  /** One container (Docker's inspect, without environment, command or health-check output). */
  get: (workspaceId: string, hostId: string, container: string) =>
    api
      .get<ApiResponse<DockerContainerDetail>>(
        `${hostsUrl(workspaceId)}/${hostId}/containers/${encodeURIComponent(container)}`
      )
      .then((res) => unwrapApiResponse(res.data)),

  act: (workspaceId: string, hostId: string, action: DockerContainerAction, containers: string[]) =>
    api.post(`${hostsUrl(workspaceId)}/${hostId}/containers/actions`, { action, containers }),

  remove: (workspaceId: string, hostId: string, name: string) =>
    api.delete(`${hostsUrl(workspaceId)}/${hostId}/containers/${encodeURIComponent(name)}`),
}

/** Networks of a Docker host with the containers attached: list, delete one (by id), remove the unused ones. */
export const dockerNetworkService = {
  getList: (workspaceId: string, hostId: string) =>
    api
      .get<ApiResponse<DockerHostNetworkList>>(`${hostsUrl(workspaceId)}/${hostId}/networks`)
      .then((res) => unwrapApiResponse(res.data)),

  remove: (workspaceId: string, hostId: string, id: string) =>
    api.delete(`${hostsUrl(workspaceId)}/${hostId}/networks/${encodeURIComponent(id)}`),

  prune: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerNetworkPrune>>(`${hostsUrl(workspaceId)}/${hostId}/networks/prune`)
      .then((res) => unwrapApiResponse(res.data)),
}

/** A Docker host's overview (daemon facts, disk use by kind, server disk) and build cache removal. */
export const dockerHostOverviewService = {
  get: (workspaceId: string, hostId: string, volumes: boolean) =>
    api
      .get<ApiResponse<DockerHostOverview>>(`${hostsUrl(workspaceId)}/${hostId}/overview`, {
        params: volumes ? { volumes: true } : undefined,
      })
      .then((res) => unwrapApiResponse(res.data)),

  pruneBuildCache: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerBuildCachePrune>>(
        `${hostsUrl(workspaceId)}/${hostId}/build-cache/prune`
      )
      .then((res) => unwrapApiResponse(res.data)),
}

/** Images of a Docker host: list, details, add / remove a tag, delete one (by id), remove the unused ones. */
export const dockerImageService = {
  getById: (workspaceId: string, hostId: string, id: string) =>
    api
      .get<ApiResponse<DockerImageDetail>>(
        `${hostsUrl(workspaceId)}/${hostId}/images/${encodeURIComponent(id)}`
      )
      .then((res) => unwrapApiResponse(res.data)),

  addTag: (workspaceId: string, hostId: string, id: string, reference: string) =>
    api
      .post<ApiResponse<DockerImageDetail>>(
        `${hostsUrl(workspaceId)}/${hostId}/images/${encodeURIComponent(id)}/tags`,
        { reference }
      )
      .then((res) => unwrapApiResponse(res.data)),

  removeTag: (workspaceId: string, hostId: string, id: string, reference: string) =>
    api
      .delete<ApiResponse<DockerImageDetail>>(
        `${hostsUrl(workspaceId)}/${hostId}/images/${encodeURIComponent(id)}/tags`,
        { params: { reference } }
      )
      .then((res) => unwrapApiResponse(res.data)),

  getList: (workspaceId: string, hostId: string) =>
    api
      .get<ApiResponse<DockerImageList>>(`${hostsUrl(workspaceId)}/${hostId}/images`)
      .then((res) => unwrapApiResponse(res.data)),

  remove: (workspaceId: string, hostId: string, id: string) =>
    api.delete(`${hostsUrl(workspaceId)}/${hostId}/images/${encodeURIComponent(id)}`),

  prune: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerImagePrune>>(`${hostsUrl(workspaceId)}/${hostId}/images/prune`)
      .then((res) => unwrapApiResponse(res.data)),
}

export const dockerTemplateService = {
  /** `includeSystem`: also the proxy's template (pages of existing applications; never offered on create). */
  getList: (workspaceId: string, includeSystem = false) =>
    api
      .get<ApiResponse<DockerTemplate[]>>(`/v1/workspaces/${workspaceId}/docker-templates`, {
        params: includeSystem ? { includeSystem } : undefined,
      })
      .then((res) => unwrapApiResponse(res.data)),
}

const domainsUrl = (workspaceId: string, appId: string) =>
  `${appsUrl(workspaceId)}/${appId}/domains`

/** Domains of a Docker application: saved at once; the route sync applies them to the host's proxy in the background. */
export const dockerDomainService = {
  getList: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<DockerDomainList>>(domainsUrl(workspaceId, appId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, appId: string, request: SaveDockerDomainRequest) =>
    api
      .post<ApiResponse<DockerDomain>>(domainsUrl(workspaceId, appId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (
    workspaceId: string,
    appId: string,
    domainId: string,
    request: SaveDockerDomainRequest
  ) =>
    api
      .put<ApiResponse<DockerDomain>>(`${domainsUrl(workspaceId, appId)}/${domainId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, appId: string, domainId: string): Promise<void> => {
    await api.delete(`${domainsUrl(workspaceId, appId)}/${domainId}`)
  },
  /**
   * `<app>.<default base domain>` with HTTPS, else (or with `test`) an sslip.io name from the host's public address
   * (HTTP only).
   */
  generate: (workspaceId: string, appId: string, test = false) =>
    api
      .post<ApiResponse<DockerDomain>>(`${domainsUrl(workspaceId, appId)}/generate`, null, {
        params: test ? { test: true } : undefined,
      })
      .then((res) => unwrapApiResponse(res.data)),
  /** Marks every domain pending: the route sync writes them again. */
  sync: (workspaceId: string, appId: string) =>
    api
      .post<ApiResponse<DockerDomainList>>(`${domainsUrl(workspaceId, appId)}/sync`)
      .then((res) => unwrapApiResponse(res.data)),
  /** Checks the public DNS of every domain again. */
  check: (workspaceId: string, appId: string) =>
    api
      .post<ApiResponse<DockerDomainList>>(`${domainsUrl(workspaceId, appId)}/check`)
      .then((res) => unwrapApiResponse(res.data)),
  checkOne: (workspaceId: string, appId: string, domainId: string) =>
    api
      .post<ApiResponse<DockerDomain>>(`${domainsUrl(workspaceId, appId)}/${domainId}/check`)
      .then((res) => unwrapApiResponse(res.data)),
  /** The DNS records still to create at the user's DNS provider. */
  getDnsEntries: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<DnsEntries>>(`${domainsUrl(workspaceId, appId)}/dns-entries`)
      .then((res) => unwrapApiResponse(res.data)),
}

/** The proxy (Traefik system app) of a Docker host and the host's public addresses. */
export const dockerProxyService = {
  get: (workspaceId: string, hostId: string) =>
    api
      .get<ApiResponse<DockerProxy>>(`${hostsUrl(workspaceId)}/${hostId}/proxy`)
      .then((res) => unwrapApiResponse(res.data)),
  install: (workspaceId: string, hostId: string, request: InstallDockerProxyRequest) =>
    api
      .post<ApiResponse<DockerProxyInstall>>(`${hostsUrl(workspaceId)}/${hostId}/proxy`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Staging ↔ production Let's Encrypt CA: moves the certificate store aside and re-applies the proxy. */
  setCa: (workspaceId: string, hostId: string, request: SetDockerProxyCaRequest) =>
    api
      .put<ApiResponse<DockerProxyCa>>(
        `${hostsUrl(workspaceId)}/${hostId}/proxy/certificate-authority`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
  setAddresses: (workspaceId: string, hostId: string, request: SetDockerHostAddressesRequest) =>
    api
      .put<ApiResponse<DockerProxy>>(`${hostsUrl(workspaceId)}/${hostId}/public-addresses`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Asks a public echo service from the host (SSH). */
  detectAddresses: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerProxy>>(`${hostsUrl(workspaceId)}/${hostId}/public-addresses/detect`)
      .then((res) => unwrapApiResponse(res.data)),
}
