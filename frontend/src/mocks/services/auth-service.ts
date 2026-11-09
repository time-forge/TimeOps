import type { CurrentUser, LoginRequest, SetupRequest } from "@/services/api/auth-service"
import { delay } from "@/mocks/delay"

// Mock mode: setup is done and any credentials sign in as a system admin.
const mockUser: CurrentUser = {
  id: "00000000-0000-7000-8000-000000000001",
  email: "admin@timeops.local",
  roles: ["system admin"],
  createdAt: new Date(0).toISOString(),
}

export const mockAuthService = {
  getSetupStatus: async () => {
    await delay()
    return { needsSetup: false }
  },
  completeSetup: async (request: SetupRequest) => {
    await delay()
    return { ...mockUser, email: request.email }
  },
  login: async (request: LoginRequest) => {
    await delay()
    return { ...mockUser, email: request.email }
  },
  logout: async () => {
    await delay()
  },
  getMe: async () => {
    await delay()
    return mockUser
  },
}
