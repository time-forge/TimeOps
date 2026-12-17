import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { UpdateUserRolesRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { userService } from "@/services/api/user-service"

export const USER_QUERY_KEYS = {
  UseGetUserList: ["UseGetUserList"],
}

export const useGetUserList = () =>
  useQuery({ queryKey: USER_QUERY_KEYS.UseGetUserList, queryFn: userService.getList })

/** The Roles page counts the users of each role; the token list loses those of a deleted user. */
const useInvalidateUsers = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: USER_QUERY_KEYS.UseGetUserList }),
      queryClient.invalidateQueries({ queryKey: ["UseGetRoleList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetRoleById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAllApiTokens"] }),
    ])
}

export const useCreateUser = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: userService.create,
    onSuccess: invalidate,
    onError: invalidate, // the chosen role may be gone: offer the ones there are
    meta: options?.meta,
  })
}

export const useUpdateUserRoles = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: ({ userId, request }: { userId: string; request: UpdateUserRolesRequest }) =>
      userService.updateRoles(userId, request),
    onSuccess: invalidate,
    onError: invalidate, // the chosen role may be gone: offer the ones there are
    meta: options?.meta,
  })
}

export const useLockUser = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: userService.lock,
    onSuccess: invalidate,
    onError: invalidate, // another system admin may have deleted the user
    meta: options?.meta,
  })
}

export const useUnlockUser = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: userService.unlock,
    onSuccess: invalidate,
    onError: invalidate, // another system admin may have deleted the user
    meta: options?.meta,
  })
}

export const useResetUserTwoFactor = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: userService.resetTwoFactor,
    onSuccess: invalidate,
    onError: invalidate, // another system admin may have deleted the user
    meta: options?.meta,
  })
}

export const useDeleteUser = (options?: ActionOptions) => {
  const invalidate = useInvalidateUsers()
  return useMutation({
    mutationFn: userService.remove,
    onSuccess: invalidate,
    onError: invalidate, // another system admin may have deleted the user
    meta: options?.meta,
  })
}
