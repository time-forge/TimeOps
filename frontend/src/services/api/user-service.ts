import type { ApiResponse } from "@/@types/common"
import type { CreateUserRequest, UpdateUserRolesRequest, User } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const baseUrl = "/v1/admin/users"

/** Users of the installation, system admins only (docs/api/users.md). */
export const userService = {
  getList: () => api.get<ApiResponse<User[]>>(baseUrl).then((res) => unwrapApiResponse(res.data)),
  create: (request: CreateUserRequest) =>
    api.post<ApiResponse<User>>(baseUrl, request).then((res) => unwrapApiResponse(res.data)),
  updateRoles: (userId: string, request: UpdateUserRolesRequest) =>
    api
      .put<ApiResponse<User>>(`${baseUrl}/${userId}/roles`, request)
      .then((res) => unwrapApiResponse(res.data)),
  lock: (userId: string) => api.post<void>(`${baseUrl}/${userId}/lock`),
  unlock: (userId: string) => api.post<void>(`${baseUrl}/${userId}/unlock`),
  resetTwoFactor: (userId: string) => api.delete<void>(`${baseUrl}/${userId}/two-factor`),
  remove: (userId: string) => api.delete<void>(`${baseUrl}/${userId}`),
}
