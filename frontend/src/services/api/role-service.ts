import type { ApiResponse } from "@/@types/common"
import type {
  CreateRoleRequest,
  Role,
  RolePermissions,
  UpdateRolePermissionsRequest,
  UpdateRoleRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const rolesUrl = "/v1/admin/roles"
const permissionsUrl = (roleId: string) => `${rolesUrl}/${roleId}/permissions`

/** The roles of the installation and what each may do, system admins only (docs/api/permissions.md). */
export const roleService = {
  getList: () => api.get<ApiResponse<Role[]>>(rolesUrl).then((res) => unwrapApiResponse(res.data)),
  getById: (roleId: string) =>
    api.get<ApiResponse<Role>>(`${rolesUrl}/${roleId}`).then((res) => unwrapApiResponse(res.data)),
  create: (request: CreateRoleRequest) =>
    api.post<ApiResponse<Role>>(rolesUrl, request).then((res) => unwrapApiResponse(res.data)),
  update: (roleId: string, request: UpdateRoleRequest) =>
    api
      .put<ApiResponse<Role>>(`${rolesUrl}/${roleId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (roleId: string): Promise<void> => {
    await api.delete(`${rolesUrl}/${roleId}`)
  },
  getPermissions: (roleId: string) =>
    api
      .get<ApiResponse<RolePermissions>>(permissionsUrl(roleId))
      .then((res) => unwrapApiResponse(res.data)),
  updatePermissions: (roleId: string, request: UpdateRolePermissionsRequest) =>
    api
      .put<ApiResponse<RolePermissions>>(permissionsUrl(roleId), request)
      .then((res) => unwrapApiResponse(res.data)),
}
