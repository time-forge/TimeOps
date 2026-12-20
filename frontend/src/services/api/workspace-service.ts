import type { ApiResponse } from "@/@types/common"
import type {
  CreateWorkspaceRequest,
  NavigationSettings,
  UpdateNavigationSettingsRequest,
  UpdateWorkspaceRequest,
  Workspace,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const navigationUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/settings/navigation`

export const workspaceService = {
  getList: () =>
    api.get<ApiResponse<Workspace[]>>("/v1/workspaces").then((res) => unwrapApiResponse(res.data)),
  /** System admins only (docs/superpowers/specs/2026-12-20-workspace-url-design.md). */
  create: (request: CreateWorkspaceRequest) =>
    api
      .post<ApiResponse<Workspace>>("/v1/workspaces", request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Permission `workspace.edit`; the default workspace keeps its slug. */
  update: (workspaceId: string, request: UpdateWorkspaceRequest) =>
    api
      .put<ApiResponse<Workspace>>(`/v1/workspaces/${workspaceId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** System admins; never the default or the last workspace. */
  remove: async (workspaceId: string) => {
    await api.delete(`/v1/workspaces/${workspaceId}`)
  },
  /** Settings → Navigation of a workspace (docs/api/settings.md). */
  getNavigation: (workspaceId: string) =>
    api
      .get<ApiResponse<NavigationSettings>>(navigationUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  updateNavigation: (workspaceId: string, request: UpdateNavigationSettingsRequest) =>
    api
      .put<ApiResponse<NavigationSettings>>(navigationUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
}
