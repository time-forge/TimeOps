import { isAxiosError } from "axios"

import type { ApiErrorResponse, ApiResponse } from "@/@types/common"

export const unwrapApiResponse = <T>(response: ApiResponse<T>): T => response.data

export function getErrorMessage(error: unknown): string {
  if (isAxiosError<ApiErrorResponse>(error)) {
    return error.response?.data?.error?.message ?? error.message
  }
  if (error instanceof Error) return error.message
  return "Something went wrong."
}
