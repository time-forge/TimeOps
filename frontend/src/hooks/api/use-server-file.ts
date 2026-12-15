import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateServerDirectoryRequest,
  DeleteServerFileRequest,
  RenameServerFileRequest,
} from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { serverFileService } from "@/services/api/server-file-service"

export const SERVER_FILE_QUERY_KEYS = {
  UseGetServerFiles: (workspaceId?: string, serverId?: string, path?: string) => [
    "UseGetServerFiles",
    workspaceId,
    serverId,
    path ?? null,
  ],
  AllOfServer: (workspaceId?: string, serverId?: string) => [
    "UseGetServerFiles",
    workspaceId,
    serverId,
  ],
}

/** One directory (no path: the login user's home). Opening a folder always asks the server again. */
export const useGetServerFiles = (
  workspaceId: string | undefined,
  serverId: string,
  path: string | undefined
) =>
  useQuery({
    queryKey: SERVER_FILE_QUERY_KEYS.UseGetServerFiles(workspaceId, serverId, path),
    queryFn: () => serverFileService.list(workspaceId!, serverId, path),
    enabled: Boolean(workspaceId),
    staleTime: 0,
    // A refused folder stays refused, and each try may wait for a connect timeout.
    retry: false,
    refetchOnWindowFocus: false,
  })

export function useInvalidateServerFiles(workspaceId: string | undefined, serverId: string) {
  const queryClient = useQueryClient()
  return () =>
    queryClient.invalidateQueries({
      queryKey: SERVER_FILE_QUERY_KEYS.AllOfServer(workspaceId, serverId),
    })
}

export const useCreateServerDirectory = (
  workspaceId: string | undefined,
  serverId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateServerFiles(workspaceId, serverId)
  return useMutation({
    mutationFn: (request: CreateServerDirectoryRequest) =>
      serverFileService.createDirectory(workspaceId!, serverId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useRenameServerFile = (
  workspaceId: string | undefined,
  serverId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateServerFiles(workspaceId, serverId)
  return useMutation({
    mutationFn: (request: RenameServerFileRequest) =>
      serverFileService.rename(workspaceId!, serverId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteServerFile = (
  workspaceId: string | undefined,
  serverId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateServerFiles(workspaceId, serverId)
  return useMutation({
    mutationFn: (request: DeleteServerFileRequest) =>
      serverFileService.remove(workspaceId!, serverId, request),
    // Also after a failure: a folder may be partly deleted.
    onSettled: invalidate,
    meta: options?.meta,
  })
}

/** Asks the Api whether the file can be read (a failed browser download shows no reason), then lets the browser save it. */
export const useDownloadServerFile = (workspaceId: string | undefined, serverId: string) =>
  useMutation({
    mutationFn: (path: string) => serverFileService.checkDownload(workspaceId!, serverId, path),
    onSuccess: (_, path) => {
      const link = document.createElement("a")
      link.href = serverFileService.downloadUrl(workspaceId!, serverId, path)
      link.download = ""
      link.click()
    },
  })
