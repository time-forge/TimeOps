import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { PipelineRunListQuery } from "@/@types/models"
import { isActive } from "@/hooks/api/use-run"
import type { ActionOptions } from "@/lib/action"
import { pipelineRunService, pipelineService } from "@/services/api/pipeline-service"

export const PIPELINE_QUERY_KEYS = {
  UseGetPipelineList: (workspaceId?: string) => ["UseGetPipelineList", workspaceId],
  UseGetPipelineById: (workspaceId?: string, pipelineId?: string) => [
    "UseGetPipelineById",
    workspaceId,
    pipelineId,
  ],
  UseValidatePipeline: (workspaceId?: string, yaml?: string) => [
    "UseValidatePipeline",
    workspaceId,
    yaml,
  ],
  /** Without a query: the prefix of every page of the pipeline (for invalidation). */
  UseGetPipelineRunList: (
    workspaceId?: string,
    pipelineId?: string,
    query?: PipelineRunListQuery
  ) => ["UseGetPipelineRunList", workspaceId, pipelineId, ...(query ? [query] : [])],
  UseGetPipelineRunById: (workspaceId?: string, runId?: string) => [
    "UseGetPipelineRunById",
    workspaceId,
    runId,
  ],
}

const ACTIVE_POLL_MS = 3000

/** Every pipeline with its newest run. Polls while one is running; a run's own page follows SignalR. */
export const useGetPipelineList = (workspaceId?: string) =>
  useQuery({
    queryKey: PIPELINE_QUERY_KEYS.UseGetPipelineList(workspaceId),
    queryFn: () => pipelineService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
    refetchInterval: (q) =>
      q.state.data?.some((p) => p.lastRun && isActive(p.lastRun)) ? ACTIVE_POLL_MS : false,
  })

export const useGetPipelineById = (workspaceId?: string, pipelineId?: string) =>
  useQuery({
    queryKey: PIPELINE_QUERY_KEYS.UseGetPipelineById(workspaceId, pipelineId),
    queryFn: () => pipelineService.getById(workspaceId!, pipelineId!),
    enabled: Boolean(workspaceId && pipelineId),
    retry: false,
  })

/** The checks of a save while typing (pass a debounced value); nothing is saved. */
export const useValidatePipeline = (workspaceId: string | undefined, yaml: string) =>
  useQuery({
    queryKey: PIPELINE_QUERY_KEYS.UseValidatePipeline(workspaceId, yaml),
    queryFn: () => pipelineService.validate(workspaceId!, yaml),
    enabled: Boolean(workspaceId && yaml.trim()),
    retry: false,
    gcTime: 0,
  })

export const useGetPipelineRunList = (
  workspaceId: string | undefined,
  pipelineId: string,
  query: PipelineRunListQuery
) =>
  useQuery({
    queryKey: PIPELINE_QUERY_KEYS.UseGetPipelineRunList(workspaceId, pipelineId, query),
    queryFn: () => pipelineRunService.getList(workspaceId!, pipelineId, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetPipelineRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: PIPELINE_QUERY_KEYS.UseGetPipelineRunById(workspaceId, runId),
    queryFn: () => pipelineRunService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

/** What a changed pipeline or run makes stale. */
const useInvalidatePipelines = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all(
      ["UseGetPipelineList", "UseGetPipelineById", "UseGetPipelineRunList"].map((key) =>
        queryClient.invalidateQueries({ queryKey: [key] })
      )
    )
}

export const useCreatePipeline = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidatePipelines()
  return useMutation({
    meta: options?.meta,
    mutationFn: (yaml: string) => pipelineService.create(workspaceId!, yaml),
    onSuccess: invalidate,
  })
}

export const useUpdatePipeline = (
  workspaceId: string | undefined,
  pipelineId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidatePipelines()
  return useMutation({
    meta: options?.meta,
    mutationFn: (yaml: string) => pipelineService.update(workspaceId!, pipelineId, yaml),
    onSuccess: invalidate,
  })
}

export const useDeletePipeline = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (pipelineId: string) => pipelineService.remove(workspaceId!, pipelineId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetPipelineList"] }),
  })
}

/** `confirmEnvironments`: the protected environments the user typed (`usePipelineStart` asks for them). */
type StartVariables = { id: string; confirmEnvironments: string[] }

export const useStartPipelineRun = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidatePipelines()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ id, confirmEnvironments }: StartVariables) =>
      pipelineRunService.start(workspaceId!, id, confirmEnvironments),
    onSuccess: invalidate,
  })
}

/** `id`: the run whose version is deployed. */
export const useDeployPipelineRun = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidatePipelines()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ id, confirmEnvironments }: StartVariables) =>
      pipelineRunService.deploy(workspaceId!, id, confirmEnvironments),
    onSuccess: invalidate,
  })
}

export const useCancelPipelineRun = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidatePipelines()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => pipelineRunService.cancel(workspaceId!, runId),
    onSuccess: invalidate,
  })
}
