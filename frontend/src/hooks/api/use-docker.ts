import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  DockerContainerAction,
  CreateDockerAppRequest,
  CreateDockerHostRequest,
  DockerAppListQuery,
  DockerAppRunListQuery,
  DockerContainerLogQuery,
  InstallDockerProxyRequest,
  SaveDockerDomainRequest,
  SetDockerHostAddressesRequest,
  SetDockerProxyCaRequest,
  StartDockerAppRunRequest,
  UpdateDockerAppRequest,
} from "@/@types/models"
import { isActive } from "@/hooks/api/use-run"
import type { ActionOptions } from "@/lib/action"
import {
  dockerAppRunService,
  dockerAppService,
  dockerContainerService,
  dockerHostContainerService,
  dockerHostOverviewService,
  dockerImageService,
  dockerNetworkService,
  dockerDomainService,
  dockerHostService,
  dockerProxyService,
  dockerTemplateService,
  dockerVolumeService,
} from "@/services/api/docker-service"

export const DOCKER_QUERY_KEYS = {
  UseGetDockerHostList: (workspaceId?: string) => ["UseGetDockerHostList", workspaceId],
  UseGetDockerTemplateList: (workspaceId?: string, includeSystem = false) => [
    "UseGetDockerTemplateList",
    workspaceId,
    includeSystem,
  ],
  UseGetDockerContainerLogs: (
    workspaceId?: string,
    hostId?: string,
    container?: string,
    query?: DockerContainerLogQuery
  ) => ["UseGetDockerContainerLogs", workspaceId, hostId, container, query],
  UseGetDockerVolumes: (
    workspaceId?: string,
    hostId?: string,
    project?: string,
    sizes?: boolean
  ) => ["UseGetDockerVolumes", workspaceId, hostId, project, sizes ?? false],
  UseGetDockerHostContainers: (workspaceId?: string, hostId?: string) => [
    "UseGetDockerHostContainers",
    workspaceId,
    hostId,
  ],
  UseGetDockerContainer: (workspaceId?: string, hostId?: string, container?: string) => [
    "UseGetDockerContainer",
    workspaceId,
    hostId,
    container,
  ],
  UseGetDockerHostOverview: (workspaceId?: string, hostId?: string, volumes?: boolean) => [
    "UseGetDockerHostOverview",
    workspaceId,
    hostId,
    volumes ?? false,
  ],
  UseGetDockerNetworks: (workspaceId?: string, hostId?: string) => [
    "UseGetDockerNetworks",
    workspaceId,
    hostId,
  ],
  UseGetDockerImages: (workspaceId?: string, hostId?: string) => [
    "UseGetDockerImages",
    workspaceId,
    hostId,
  ],
  UseGetDockerImage: (workspaceId?: string, hostId?: string, id?: string) => [
    "UseGetDockerImage",
    workspaceId,
    hostId,
    id,
  ],
  UseGetDockerAppList: (workspaceId?: string, query?: DockerAppListQuery) =>
    query ? ["UseGetDockerAppList", workspaceId, query] : ["UseGetDockerAppList", workspaceId],
  UseGetDockerAppById: (workspaceId?: string, appId?: string) => [
    "UseGetDockerAppById",
    workspaceId,
    appId,
  ],
  UseGetDockerAppStats: (workspaceId?: string, appId?: string) => [
    "UseGetDockerAppStats",
    workspaceId,
    appId,
  ],
  UseGetDockerAppRunList: (workspaceId?: string, query?: DockerAppRunListQuery) =>
    query
      ? ["UseGetDockerAppRunList", workspaceId, query]
      : ["UseGetDockerAppRunList", workspaceId],
  UseGetDockerDomainList: (workspaceId?: string, appId?: string) => [
    "UseGetDockerDomainList",
    workspaceId,
    appId,
  ],
  UseGetDockerDnsEntries: (workspaceId?: string, appId?: string) => [
    "UseGetDockerDnsEntries",
    workspaceId,
    appId,
  ],
  UseGetDockerProxy: (workspaceId?: string, hostId?: string) => [
    "UseGetDockerProxy",
    workspaceId,
    hostId,
  ],
  UseGetDockerAppRunById: (workspaceId?: string, runId?: string) => [
    "UseGetDockerAppRunById",
    workspaceId,
    runId,
  ],
}

const ACTIVE_POLL_MS = 3000

export const useGetDockerHostList = (workspaceId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostList(workspaceId),
    queryFn: () => dockerHostService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

const useInvalidateHosts = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerHostList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetServerList"] }),
    ])
}

export const useCreateDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (request: CreateDockerHostRequest) =>
      dockerHostService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useCheckDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (hostId: string) => dockerHostService.check(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (hostId: string) => dockerHostService.remove(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useGetDockerAppList = (workspaceId: string | undefined, query: DockerAppListQuery) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppList(workspaceId, query),
    queryFn: () => dockerAppService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
  })

export const useGetDockerAppById = (workspaceId?: string, appId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppById(workspaceId, appId),
    queryFn: () => dockerAppService.getById(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId),
    retry: false,
  })

/** How often the Overview tab reads CPU and memory: the Api caches each container for the same 15 s. */
export const DOCKER_STATS_INTERVAL_MS = 15_000

/** CPU and memory while `enabled` (the Overview tab is shown); polling pauses while the browser tab is hidden. */
export const useGetDockerAppStats = (workspaceId?: string, appId?: string, enabled = true) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppStats(workspaceId, appId),
    queryFn: () => dockerAppService.getStats(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId) && enabled,
    refetchInterval: DOCKER_STATS_INTERVAL_MS,
    refetchIntervalInBackground: false,
    retry: false,
  })

const useInvalidateApps = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerHostList"] }),
      // Environments count their Docker apps.
      queryClient.invalidateQueries({ queryKey: ["UseGetEnvironmentList"] }),
    ])
}

export const useCreateDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: (request: CreateDockerAppRequest) => dockerAppService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: ({ appId, request }: { appId: string; request: UpdateDockerAppRequest }) =>
      dockerAppService.update(workspaceId!, appId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useRefreshDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: (appId: string) => dockerAppService.refresh(workspaceId!, appId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Reveals a stored template secret input; the value is never put in the query cache. */
export const useRevealDockerTemplateValue = (workspaceId?: string, options?: ActionOptions) =>
  useMutation({
    mutationFn: ({ appId, input }: { appId: string; input: string }) =>
      dockerAppService.revealTemplateValue(workspaceId!, appId, input),
    meta: options?.meta,
  })

export const useDeleteDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: ({
      appId,
      ...options
    }: {
      appId: string
      forget: boolean
      uninstall: boolean
      deleteVolumes: boolean
      confirmEnvironment?: string | null
    }) => dockerAppService.remove(workspaceId!, appId, options),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Runs of one Docker application or of all (newest first); polls while one on the page is active. */
export const useGetDockerAppRunList = (
  workspaceId: string | undefined,
  query: DockerAppRunListQuery
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunList(workspaceId, query),
    queryFn: () => dockerAppRunService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetDockerAppRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunById(workspaceId, runId),
    queryFn: () => dockerAppRunService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useStartDockerAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ appId, request }: { appId: string; request: StartDockerAppRunRequest }) =>
      dockerAppRunService.start(workspaceId!, appId, request),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppRunList"] }),
        queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
      ]),
    meta: options?.meta,
  })
}

export const useCancelDockerAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (runId: string) => dockerAppRunService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppRunList"] }),
    meta: options?.meta,
  })
}

/** Built-in templates; they change only with a TimeOps release. `includeSystem` for pages of existing applications. */
export const useGetDockerTemplateList = (workspaceId?: string, includeSystem = false) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerTemplateList(workspaceId, includeSystem),
    queryFn: () => dockerTemplateService.getList(workspaceId!, includeSystem),
    enabled: Boolean(workspaceId),
    staleTime: Infinity,
  })

/** Every read opens an SSH session to the host: slower than the cluster pages' 5 seconds. */
export const DOCKER_LOG_POLL_MS = 10_000

/** A container's log; reads again while `live`. Shown only: dropped from the cache when the sheet closes. */
export const useGetDockerContainerLogs = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  container: string | undefined,
  query: DockerContainerLogQuery,
  live: boolean
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerContainerLogs(workspaceId, hostId, container, query),
    queryFn: () => dockerContainerService.getLogs(workspaceId!, hostId!, container!, query),
    enabled: Boolean(workspaceId && hostId && container),
    refetchInterval: live ? DOCKER_LOG_POLL_MS : false,
    refetchIntervalInBackground: false,
    retry: false,
    placeholderData: (previous) => previous,
    gcTime: 0,
  })

/** The route sync works in the background: poll while a domain is still pending. */
const DOMAIN_POLL_MS = 2000

export const useGetDockerDomainList = (workspaceId?: string, appId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerDomainList(workspaceId, appId),
    queryFn: () => dockerDomainService.getList(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId),
    refetchInterval: (q) =>
      q.state.data?.domains.some((d) => d.routeStatus === "pending") ? DOMAIN_POLL_MS : false,
  })

export const useGetDockerDnsEntries = (workspaceId?: string, appId?: string, enabled = true) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerDnsEntries(workspaceId, appId),
    queryFn: () => dockerDomainService.getDnsEntries(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId && enabled),
  })

const useInvalidateDomains = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerDomainList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerDnsEntries"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerProxy"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDomainList"] }),
    ])
}

export const useSaveDockerDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateDomains()
  return useMutation({
    mutationFn: ({
      appId,
      domainId,
      request,
    }: {
      appId: string
      domainId?: string
      request: SaveDockerDomainRequest
    }) =>
      domainId
        ? dockerDomainService.update(workspaceId!, appId, domainId, request)
        : dockerDomainService.create(workspaceId!, appId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteDockerDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateDomains()
  return useMutation({
    mutationFn: ({ appId, domainId }: { appId: string; domainId: string }) =>
      dockerDomainService.remove(workspaceId!, appId, domainId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useGenerateDockerDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateDomains()
  return useMutation({
    mutationFn: ({ appId, test = false }: { appId: string; test?: boolean }) =>
      dockerDomainService.generate(workspaceId!, appId, test),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useSyncDockerDomains = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateDomains()
  return useMutation({
    mutationFn: (appId: string) => dockerDomainService.sync(workspaceId!, appId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useCheckDockerDomains = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateDomains()
  return useMutation({
    mutationFn: async ({ appId, domainId }: { appId: string; domainId?: string }) => {
      if (domainId) await dockerDomainService.checkOne(workspaceId!, appId, domainId)
      else await dockerDomainService.check(workspaceId!, appId)
    },
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useGetDockerProxy = (workspaceId?: string, hostId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerProxy(workspaceId, hostId),
    queryFn: () => dockerProxyService.get(workspaceId!, hostId!),
    enabled: Boolean(workspaceId && hostId),
  })

const useInvalidateProxy = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerProxy"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerDomainList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppRunList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerHostList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDomainList"] }),
    ])
}

export const useInstallDockerProxy = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateProxy()
  return useMutation({
    mutationFn: ({ hostId, request }: { hostId: string; request: InstallDockerProxyRequest }) =>
      dockerProxyService.install(workspaceId!, hostId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useSetDockerProxyCa = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateProxy()
  return useMutation({
    mutationFn: ({ hostId, request }: { hostId: string; request: SetDockerProxyCaRequest }) =>
      dockerProxyService.setCa(workspaceId!, hostId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useSetDockerHostAddresses = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateProxy()
  return useMutation({
    mutationFn: ({ hostId, request }: { hostId: string; request: SetDockerHostAddressesRequest }) =>
      dockerProxyService.setAddresses(workspaceId!, hostId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDetectDockerHostAddresses = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateProxy()
  return useMutation({
    mutationFn: (hostId: string) => dockerProxyService.detectAddresses(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/**
 * A compose project's volumes and bind mounts (no `project`: every volume of the host), read from the host (an SSH
 * session per read: no polling). `sizes` measures the volumes too (Docker walks the files: slow on large volumes).
 */
export const useGetDockerVolumes = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  project: string | undefined,
  sizes: boolean
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerVolumes(workspaceId, hostId, project, sizes),
    queryFn: () => dockerVolumeService.getList(workspaceId!, hostId!, project, sizes),
    enabled: Boolean(workspaceId && hostId),
    retry: false,
    placeholderData: (previous) => previous,
  })

/** Removes a volume (its data is gone); the project's volume lists are read again. */
export const useDeleteDockerVolume = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ hostId, name }: { hostId: string; name: string }) =>
      dockerVolumeService.remove(workspaceId!, hostId, name),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerVolumes", workspaceId] }),
    meta: options?.meta,
  })
}

/** Host pages read the daemon again this often while Live is on (an SSH session per read). */
export const DOCKER_HOST_POLL_MS = 15_000

/** Every container of a Docker host, with who owns it; reads again while `live`. */
export const useGetDockerHostContainers = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  live: boolean
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostContainers(workspaceId, hostId),
    queryFn: () => dockerHostContainerService.getList(workspaceId!, hostId!),
    enabled: Boolean(workspaceId && hostId),
    refetchInterval: live ? DOCKER_HOST_POLL_MS : false,
    refetchIntervalInBackground: false,
    retry: false,
    placeholderData: (previous) => previous,
  })

/** One container of a Docker host in detail; reads again while `live`. */
export const useGetDockerContainer = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  container: string | undefined,
  live: boolean
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerContainer(workspaceId, hostId, container),
    queryFn: () => dockerHostContainerService.get(workspaceId!, hostId!, container!),
    enabled: Boolean(workspaceId && hostId && container),
    refetchInterval: live ? DOCKER_HOST_POLL_MS : false,
    refetchIntervalInBackground: false,
    retry: false,
    placeholderData: (previous) => previous,
  })

/** Every network of a Docker host with the containers attached; read on open and Refresh (networks rarely change). */
export const useGetDockerNetworks = (workspaceId: string | undefined, hostId: string | undefined) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerNetworks(workspaceId, hostId),
    queryFn: () => dockerNetworkService.getList(workspaceId!, hostId!),
    enabled: Boolean(workspaceId && hostId),
    retry: false,
    placeholderData: (previous) => previous,
  })

/** What a container or image change can make stale: host lists, volumes, and the apps (their stored containers). */
const useInvalidateHostObjects = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      // Each key's first element: every host, project and app at once.
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostContainers().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerContainer().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerNetworks().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostOverview().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerImages().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerImage().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerVolumes().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppById().slice(0, 1),
      }),
      queryClient.invalidateQueries({
        queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppList().slice(0, 1),
      }),
    ])
}

/** Starts, stops or restarts containers of a host, one by one in the order given. */
export const useDockerContainerAction = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({
      hostId,
      action,
      containers,
    }: {
      hostId: string
      action: DockerContainerAction
      containers: string[]
    }) => dockerHostContainerService.act(workspaceId!, hostId, action, containers),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Removes a container (running or not); its named volumes stay. */
export const useDeleteDockerContainer = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ hostId, name }: { hostId: string; name: string }) =>
      dockerHostContainerService.remove(workspaceId!, hostId, name),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Every image of a Docker host with the containers using it. */
export const useGetDockerImages = (workspaceId: string | undefined, hostId: string | undefined) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerImages(workspaceId, hostId),
    queryFn: () => dockerImageService.getList(workspaceId!, hostId!),
    enabled: Boolean(workspaceId && hostId),
    retry: false,
    placeholderData: (previous) => previous,
  })

export const useDeleteDockerImage = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ hostId, id }: { hostId: string; id: string }) =>
      dockerImageService.remove(workspaceId!, hostId, id),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** One image's details (never its environment, command or entrypoint) with the containers using it. */
export const useGetDockerImage = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  id: string | undefined
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerImage(workspaceId, hostId, id),
    queryFn: () => dockerImageService.getById(workspaceId!, hostId!, id!),
    enabled: Boolean(workspaceId && hostId && id),
    retry: false,
  })

/** Adds a tag to an image (Docker moves it from another image that had it). */
export const useAddDockerImageTag = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ hostId, id, reference }: { hostId: string; id: string; reference: string }) =>
      dockerImageService.addTag(workspaceId!, hostId, id, reference),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Removes one tag of an image that has others (the last tag is refused: delete the image instead). */
export const useRemoveDockerImageTag = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ hostId, id, reference }: { hostId: string; id: string; reference: string }) =>
      dockerImageService.removeTag(workspaceId!, hostId, id, reference),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Removes every image no container uses; answers how many and the space reclaimed. */
export const usePruneDockerImages = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: (hostId: string) => dockerImageService.prune(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteDockerNetwork = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ hostId, id }: { hostId: string; id: string }) =>
      dockerNetworkService.remove(workspaceId!, hostId, id),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Removes every network of the host no container uses (TimeOps' and Docker's own are kept). */
export const usePruneDockerNetworks = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: (hostId: string) => dockerNetworkService.prune(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Starts, stops or restarts an application (its containers in dependency order). */
export const useControlDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: ({ appId, action }: { appId: string; action: DockerContainerAction }) =>
      dockerAppService.control(workspaceId!, appId, action),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** A Docker host's overview; volume sizes only when asked (measuring them can take minutes). Read on open and Refresh. */
export const useGetDockerHostOverview = (
  workspaceId: string | undefined,
  hostId: string | undefined,
  volumes: boolean
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostOverview(workspaceId, hostId, volumes),
    queryFn: () => dockerHostOverviewService.get(workspaceId!, hostId!, volumes),
    enabled: Boolean(workspaceId && hostId),
    retry: false,
    placeholderData: (previous) => previous,
  })

/** Removes every build cache entry not in use; answers how many and the space reclaimed. */
export const usePruneDockerBuildCache = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHostObjects()
  return useMutation({
    mutationFn: (hostId: string) => dockerHostOverviewService.pruneBuildCache(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
