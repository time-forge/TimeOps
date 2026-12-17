import axios, { isAxiosError } from "axios"

import { getErrorCode } from "@/lib/api-response"
import { TWO_FACTOR_SETUP_REQUIRED } from "@/lib/two-factor"

// Relative base URL only: the same build runs behind the Vite proxy, the Api, and the desktop shell.
// Auth is the same-origin session cookie (HttpOnly, SameSite=Strict): nothing to attach here.
export const api = axios.create({
  baseURL: "/api",
  withCredentials: true,
})

export const isUnauthorized = (error: unknown) =>
  isAxiosError(error) && error.response?.status === 401

/**
 * Calls `onUnauthorized` when any request outside `ignorePrefix` (the auth endpoints, which pages handle themselves)
 * answers 401, e.g. when the session expired while a page was open. The request still fails for its caller.
 */
export function onUnauthorizedResponse(ignorePrefix: string, onUnauthorized: () => void) {
  api.interceptors.response.use(undefined, (error: unknown) => {
    if (
      isUnauthorized(error) &&
      isAxiosError(error) &&
      !error.config?.url?.startsWith(ignorePrefix)
    ) {
      onUnauthorized()
    }
    return Promise.reject(error)
  })
}

/** Calls `onRequired` when the Api refuses a request because the user must set up two-factor authentication first. */
export function onTwoFactorSetupRequired(onRequired: () => void) {
  api.interceptors.response.use(undefined, (error: unknown) => {
    if (getErrorCode(error) === TWO_FACTOR_SETUP_REQUIRED) onRequired()
    return Promise.reject(error)
  })
}
