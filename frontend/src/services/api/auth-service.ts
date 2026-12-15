import type { components } from "@/@types/api.gen"
import type { ApiResponse } from "@/@types/common"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

export type CurrentUser = components["schemas"]["CurrentUserResponse"]
export type SetupStatus = components["schemas"]["SetupStatusResponse"]
export type SetupRequest = components["schemas"]["SetupRequest"]
export type ChangePasswordRequest = components["schemas"]["ChangePasswordRequest"]
export type LoginRequest = components["schemas"]["LoginRequest"]

/** Prefix of every auth endpoint; the global 401 handler ignores these (the pages handle their own errors). */
export const AUTH_BASE_URL = "/v1/auth"

export const authService = {
  getSetupStatus: () =>
    api
      .get<ApiResponse<SetupStatus>>(`${AUTH_BASE_URL}/setup`)
      .then((res) => unwrapApiResponse(res.data)),
  completeSetup: (request: SetupRequest) =>
    api
      .post<ApiResponse<CurrentUser>>(`${AUTH_BASE_URL}/setup`, request)
      .then((res) => unwrapApiResponse(res.data)),
  login: (request: LoginRequest) =>
    api
      .post<ApiResponse<CurrentUser>>(`${AUTH_BASE_URL}/login`, request)
      .then((res) => unwrapApiResponse(res.data)),
  logout: async (): Promise<void> => {
    await api.post(`${AUTH_BASE_URL}/logout`)
  },
  changePassword: (request: ChangePasswordRequest) =>
    api
      .put<ApiResponse<CurrentUser>>(`${AUTH_BASE_URL}/password`, request)
      .then((res) => unwrapApiResponse(res.data)),
  getMe: () =>
    api
      .get<ApiResponse<CurrentUser>>(`${AUTH_BASE_URL}/me`)
      .then((res) => unwrapApiResponse(res.data)),
}
