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

/** The Api's error code (`error.code` of the envelope), e.g. to branch on a conflict. */
export function getErrorCode(error: unknown): string | undefined {
  return isAxiosError<ApiErrorResponse>(error) ? error.response?.data?.error?.code : undefined
}

/** The Api's validation details (`error.details`: field → messages), e.g. per template input. */
export function getErrorDetails(error: unknown): Record<string, string[]> | undefined {
  return isAxiosError<ApiErrorResponse>(error)
    ? ((error.response?.data?.error?.details as Record<string, string[]> | null | undefined) ??
        undefined)
    : undefined
}
