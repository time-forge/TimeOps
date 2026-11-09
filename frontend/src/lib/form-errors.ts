import { isAxiosError } from "axios"
import type { FieldValues, Path, UseFormSetError } from "react-hook-form"

import type { ApiErrorResponse } from "@/@types/common"
import { getErrorMessage } from "@/lib/api-response"

type ApiErrorOptions<T extends FieldValues> = {
  /** Api field path → form field, e.g. `"auth.privateKey"` → `"privateKey"`. */
  fieldMap?: Record<string, Path<T>>
  /** Error code → form field, e.g. `SERVER_NAME_TAKEN` → `"name"`. */
  codeFields?: Record<string, Path<T>>
}

/**
 * Puts the Api's errors under their inputs: `details` (`VALIDATION_FAILED`, `SERVER_INVALID_KEY`) by field name, and
 * the codes in `codeFields` on their field. Returns the message for the box above the form, or null when every
 * error landed on a field.
 */
export function applyApiErrors<T extends FieldValues>(
  error: unknown,
  fields: readonly Path<T>[],
  setError: UseFormSetError<T>,
  options: ApiErrorOptions<T> = {}
): string | null {
  const body = isAxiosError<ApiErrorResponse>(error) ? error.response?.data?.error : null
  const codeField = body ? options.codeFields?.[body.code] : undefined
  if (body && codeField) {
    setError(codeField, { type: "server", message: body.message })
    return null
  }
  const details = body?.details
  if (!details) return getErrorMessage(error)

  let unplaced = false
  for (const [field, messages] of Object.entries(details)) {
    const target = options.fieldMap?.[field] ?? fields.find((f) => f === field)
    if (target) setError(target, { type: "server", message: messages.join(" ") })
    else unplaced = true
  }
  return unplaced ? getErrorMessage(error) : null
}
