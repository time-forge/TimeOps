import type { components } from "@/@types/api.gen"
import type { ApiResponse } from "@/@types/common"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"
import { AUTH_BASE_URL } from "@/services/api/auth-service"

export type TwoFactorStatus = components["schemas"]["TwoFactorStatusResponse"]
export type TwoFactorSetup = components["schemas"]["TwoFactorSetupResponse"]
export type ConfirmTwoFactorRequest = components["schemas"]["ConfirmTwoFactorRequest"]
export type EnableTwoFactorRequest = components["schemas"]["EnableTwoFactorRequest"]
export type TwoFactorRequirement = components["schemas"]["TwoFactorRequirement"]
export type TwoFactorRequirementSetting = components["schemas"]["TwoFactorRequirementResponse"]
export type UpdateTwoFactorRequirementRequest =
  components["schemas"]["UpdateTwoFactorRequirementRequest"]
export type RecoveryCodes = components["schemas"]["RecoveryCodesResponse"]

const BASE_URL = `${AUTH_BASE_URL}/two-factor`
const REQUIREMENT_URL = "/v1/admin/settings/two-factor"

/** Two-factor authentication of the signed-in user (docs/api/auth.md). */
export const twoFactorService = {
  getStatus: () =>
    api.get<ApiResponse<TwoFactorStatus>>(BASE_URL).then((res) => unwrapApiResponse(res.data)),
  beginSetup: (request: ConfirmTwoFactorRequest) =>
    api
      .post<ApiResponse<TwoFactorSetup>>(`${BASE_URL}/setup`, request)
      .then((res) => unwrapApiResponse(res.data)),
  enable: (request: EnableTwoFactorRequest) =>
    api
      .post<ApiResponse<RecoveryCodes>>(`${BASE_URL}/enable`, request)
      .then((res) => unwrapApiResponse(res.data)),
  replaceRecoveryCodes: (request: ConfirmTwoFactorRequest) =>
    api
      .post<ApiResponse<RecoveryCodes>>(`${BASE_URL}/recovery-codes`, request)
      .then((res) => unwrapApiResponse(res.data)),
  disable: async (request: ConfirmTwoFactorRequest): Promise<void> => {
    await api.post(`${BASE_URL}/disable`, request)
  },
  /** Who must use it: the whole installation, system admins only. */
  getRequirement: () =>
    api
      .get<ApiResponse<TwoFactorRequirementSetting>>(REQUIREMENT_URL)
      .then((res) => unwrapApiResponse(res.data)),
  updateRequirement: (request: UpdateTwoFactorRequirementRequest) =>
    api
      .put<ApiResponse<TwoFactorRequirementSetting>>(REQUIREMENT_URL, request)
      .then((res) => unwrapApiResponse(res.data)),
}
