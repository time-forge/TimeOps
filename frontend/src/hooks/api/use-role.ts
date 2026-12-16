import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { UpdateRolePermissionsRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { roleService } from "@/services/api/role-service"

export const ROLE_QUERY_KEYS = {
  UseGetRoleList: ["UseGetRoleList"],
  UseGetRoleById: (roleId: string) => ["UseGetRoleById", roleId],
  UseGetRolePermissions: (roleId: string) => ["UseGetRolePermissions", roleId],
}

export const useGetRoleList = () =>
  useQuery({ queryKey: ROLE_QUERY_KEYS.UseGetRoleList, queryFn: roleService.getList })

export const useGetRoleById = (roleId: string) =>
  useQuery({
    queryKey: ROLE_QUERY_KEYS.UseGetRoleById(roleId),
    queryFn: () => roleService.getById(roleId),
  })

export const useGetRolePermissions = (roleId: string) =>
  useQuery({
    queryKey: ROLE_QUERY_KEYS.UseGetRolePermissions(roleId),
    queryFn: () => roleService.getPermissions(roleId),
  })

export const useCreateRole = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: roleService.create,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ROLE_QUERY_KEYS.UseGetRoleList }),
    meta: options?.meta,
  })
}

export const useRenameRole = (roleId: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (name: string) => roleService.update(roleId, { name }),
    onSuccess: (saved) => {
      queryClient.setQueryData(ROLE_QUERY_KEYS.UseGetRoleById(roleId), saved)
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: ROLE_QUERY_KEYS.UseGetRoleList }),
        // Users are listed with the names of their roles.
        queryClient.invalidateQueries({ queryKey: ["UseGetUserList"] }),
      ])
    },
    meta: options?.meta,
  })
}

export const useDeleteRole = (roleId: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => roleService.remove(roleId),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ROLE_QUERY_KEYS.UseGetRoleList }),
        // Its page is still open: reading the role again now would only show "not found".
        queryClient.invalidateQueries({
          queryKey: ROLE_QUERY_KEYS.UseGetRoleById(roleId),
          refetchType: "none",
        }),
      ]),
    // Refused because someone got the role meanwhile: show how many have it now.
    onError: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ROLE_QUERY_KEYS.UseGetRoleList }),
        queryClient.invalidateQueries({ queryKey: ROLE_QUERY_KEYS.UseGetRoleById(roleId) }),
      ]),
    meta: options?.meta,
  })
}

export const useUpdateRolePermissions = (roleId: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  const queryKey = ROLE_QUERY_KEYS.UseGetRolePermissions(roleId)
  return useMutation({
    mutationFn: (request: UpdateRolePermissionsRequest) =>
      roleService.updatePermissions(roleId, request),
    onSuccess: (saved) => queryClient.setQueryData(queryKey, saved),
    // Refused because someone else saved first: show what they saved.
    onError: () => queryClient.invalidateQueries({ queryKey }),
    meta: options?.meta,
  })
}
