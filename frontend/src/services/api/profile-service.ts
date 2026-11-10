import type { ApiResponse } from "@/@types/common"
import type {
  CreateProfileRequest,
  ProfileSummary,
  ProfileTemplate,
  ProfileValidation,
  WorkspaceProfile,
  WorkspaceProfileDetail,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const TEMPLATES_URL = "/v1/profile-templates"
const profilesUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/profiles`

/** Templates (global, read-only) and the workspace's own profiles. */
export const profileService = {
  getTemplates: (search?: string) =>
    api
      .get<ApiResponse<ProfileSummary[]>>(TEMPLATES_URL, {
        params: search ? { search } : undefined,
      })
      .then((res) => unwrapApiResponse(res.data)),
  getTemplate: (name: string) =>
    api
      .get<ApiResponse<ProfileTemplate>>(`${TEMPLATES_URL}/${encodeURIComponent(name)}`)
      .then((res) => unwrapApiResponse(res.data)),
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<WorkspaceProfile[]>>(profilesUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, profileId: string) =>
    api
      .get<ApiResponse<WorkspaceProfileDetail>>(`${profilesUrl(workspaceId)}/${profileId}`)
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateProfileRequest) =>
    api
      .post<ApiResponse<WorkspaceProfileDetail>>(profilesUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, profileId: string, yaml: string) =>
    api
      .put<ApiResponse<WorkspaceProfileDetail>>(`${profilesUrl(workspaceId)}/${profileId}`, {
        yaml,
      })
      .then((res) => unwrapApiResponse(res.data)),
  delete: (workspaceId: string, profileId: string) =>
    api.delete(`${profilesUrl(workspaceId)}/${profileId}`).then(() => undefined),
  validate: (workspaceId: string, yaml: string) =>
    api
      .post<ApiResponse<ProfileValidation>>(`${profilesUrl(workspaceId)}/validate`, { yaml })
      .then((res) => unwrapApiResponse(res.data)),
}
