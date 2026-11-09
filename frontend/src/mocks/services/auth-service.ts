import { AxiosError, AxiosHeaders } from "axios"

import type { ApiErrorResponse } from "@/@types/common"
import type { CurrentUser, LoginRequest, SetupRequest } from "@/services/api/auth-service"
import { delay } from "@/mocks/delay"

// Mock mode behaves like the Api: setup is done, nobody is signed in until /login, any credentials work, and the
// session survives a reload (sessionStorage) but not a new tab/browser.
const SESSION_KEY = "timeops.mock.session"

const mockUser: CurrentUser = {
  id: "00000000-0000-7000-8000-000000000001",
  email: "admin@timeops.local",
  roles: ["system admin"],
  createdAt: new Date(0).toISOString(),
}

function readSession(): CurrentUser | null {
  try {
    const raw = sessionStorage.getItem(SESSION_KEY)
    return raw ? (JSON.parse(raw) as CurrentUser) : null
  } catch {
    return null
  }
}

function writeSession(user: CurrentUser | null) {
  try {
    if (user) sessionStorage.setItem(SESSION_KEY, JSON.stringify(user))
    else sessionStorage.removeItem(SESSION_KEY)
  } catch {
    // Storage blocked: the session only lasts until the next reload.
  }
}

let session = readSession()

function signIn(email: string): CurrentUser {
  session = { ...mockUser, email: email.trim() }
  writeSession(session)
  return session
}

/** Same shape as the Api's 401, so `isUnauthorized` and the route guard treat it the same way. */
function unauthorized(): AxiosError<ApiErrorResponse> {
  const config = { headers: new AxiosHeaders() }
  return new AxiosError(
    "Request failed with status code 401",
    AxiosError.ERR_BAD_REQUEST,
    config,
    null,
    {
      status: 401,
      statusText: "Unauthorized",
      headers: {},
      config,
      data: {
        success: false,
        traceId: "mock",
        error: { code: "UNAUTHORIZED", message: "Sign in to continue." },
      },
    }
  )
}

export const mockAuthService = {
  getSetupStatus: async () => {
    await delay()
    return { needsSetup: false }
  },
  completeSetup: async (request: SetupRequest) => {
    await delay()
    return signIn(request.email)
  },
  login: async (request: LoginRequest) => {
    await delay()
    return signIn(request.email)
  },
  logout: async () => {
    await delay()
    session = null
    writeSession(null)
  },
  getMe: async () => {
    await delay()
    if (!session) throw unauthorized()
    return session
  },
}
