import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { UpdateUserRolesRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { userService } from "@/services/api/user-service"

export const USER_QUERY_KEYS = {
  UseGetUserList: ["UseGetUserList"],
}

export const useGetUserList = () =>
  useQuery({ queryKey: USER_QUERY_KEYS.UseGetUserList, queryFn: userService.getList })

export const useCreateUser = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: userService.create,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: USER_QUERY_KEYS.UseGetUserList }),
    meta: options?.meta,
  })
}

export const useUpdateUserRoles = (options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ userId, request }: { userId: string; request: UpdateUserRolesRequest }) =>
      userService.updateRoles(userId, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: USER_QUERY_KEYS.UseGetUserList }),
    meta: options?.meta,
  })
}
