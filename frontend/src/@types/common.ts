// Response envelope of every /api/v1 endpoint (see TimeOps.Api ApiResults).
export type ApiResponse<T> = {
  success: true
  traceId: string
  data: T
}

// Error standard: backend .claude/rules/backend.md "Errors". Branch on `code` (stable, UPPER_SNAKE_CASE), never on
// `message`. `details` is only set for VALIDATION_FAILED: camelCase field name → messages.
export type ApiError = {
  code: string
  message: string
  details?: Record<string, string[]> | null
}

export type ApiErrorResponse = {
  success: false
  traceId: string
  error: ApiError
}
