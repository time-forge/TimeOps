import { isAxiosError } from "axios"
import type { FieldValues, Path, UseFormSetError } from "react-hook-form"

import type { ApiErrorResponse } from "@/@types/common"
import { getErrorMessage } from "@/lib/api-response"

/**
 * Puts the Api's field errors (`VALIDATION_FAILED` → `details.email`, `details.password`) under their inputs.
 * Returns the message for the box above the form, or null when every error landed on a field.
 */
export function applyApiErrors<T extends FieldValues>(
  error: unknown,
  fields: readonly Path<T>[],
  setError: UseFormSetError<T>
): string | null {
  const details = isAxiosError<ApiErrorResponse>(error)
    ? error.response?.data?.error?.details
    : null
  if (!details) return getErrorMessage(error)

  let unplaced = false
  for (const [field, messages] of Object.entries(details)) {
    const target = fields.find((f) => f === field)
    if (target) setError(target, { type: "server", message: messages.join(" ") })
    else unplaced = true
  }
  return unplaced ? getErrorMessage(error) : null
}
