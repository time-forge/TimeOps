import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { ActionOptions } from "@/lib/action"
import { chartService } from "@/services/api/chart-service"

export const CHART_QUERY_KEYS = {
  UseGetChartRepositories: (workspaceId?: string) => ["UseGetChartRepositories", workspaceId],
  UseGetChartList: (workspaceId?: string, repo?: string) => ["UseGetChartList", workspaceId, repo],
  UseGetChartDetail: (workspaceId?: string, repo?: string, name?: string, version?: string) => [
    "UseGetChartDetail",
    workspaceId,
    repo,
    name,
    version,
  ],
}

export const useGetChartRepositories = (workspaceId?: string) =>
  useQuery({
    queryKey: CHART_QUERY_KEYS.UseGetChartRepositories(workspaceId),
    queryFn: () => chartService.getRepositories(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** The Api caches indexes for 5 minutes; a remote repository error is not worth retrying at once. */
export const useGetChartList = (workspaceId?: string, repo?: string) =>
  useQuery({
    queryKey: CHART_QUERY_KEYS.UseGetChartList(workspaceId, repo),
    queryFn: () => chartService.getList(workspaceId!, repo!),
    enabled: Boolean(workspaceId && repo),
    retry: false,
    staleTime: 5 * 60_000,
    refetchOnWindowFocus: false,
  })

export const useGetChartDetail = (
  workspaceId?: string,
  repo?: string,
  name?: string,
  version?: string
) =>
  useQuery({
    queryKey: CHART_QUERY_KEYS.UseGetChartDetail(workspaceId, repo, name, version),
    queryFn: () => chartService.getDetail(workspaceId!, repo!, name!, version),
    enabled: Boolean(workspaceId && repo && name),
    retry: false,
    staleTime: 30 * 60_000,
    refetchOnWindowFocus: false,
  })

/** Re-reads the repository's index now (the Api revalidates with the ETag) and replaces the cached list. */
export const useRefreshChartList = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (repo: string) => chartService.getList(workspaceId!, repo, true),
    onSuccess: (data, repo) =>
      queryClient.setQueryData(CHART_QUERY_KEYS.UseGetChartList(workspaceId, repo), data),
    meta: options?.meta,
  })
}
