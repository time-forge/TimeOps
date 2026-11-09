// Response envelope of every /api/v1 endpoint (see TimeOps.Api ApiResults).
export type ApiResponse<T> = {
  success: true
  traceId: string
  data: T
}

export type ApiFieldError = {
  code: string | null
  message: string
}

export type ApiError = {
  code: string | null
  message: string
  details?: Record<string, ApiFieldError[]> | null
}

export type ApiErrorResponse = {
  success: false
  traceId: string
  error: ApiError
}
