import { act, waitFor } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import { useChangePassword, useCompleteSetup, useLogin } from "@/hooks/api/use-auth"
import { authService, type CurrentUser } from "@/services/api/auth-service"
import { apiError, renderHookWithQuery } from "@/test/render"

const user = { email: "ada@example.com", roles: [] } as unknown as CurrentUser

describe.each([
  { name: "useLogin", hook: useLogin, method: "login" },
  { name: "useCompleteSetup", hook: useCompleteSetup, method: "completeSetup" },
  { name: "useChangePassword", hook: useChangePassword, method: "changePassword" },
] as const)("$name", ({ hook, method }) => {
  it.each(["accepted", "refused"])("drops an %s password when the page is left", async (answer) => {
    const call = vi.spyOn(authService, method)
    if (answer === "accepted") call.mockResolvedValue(user)
    else call.mockRejectedValue(apiError(401, "AUTH_INVALID_CREDENTIALS"))
    const { result, unmount, queryClient } = renderHookWithQuery(() => hook())

    act(() => result.current.mutate({ password: "typed password" } as never))
    await waitFor(() => expect(result.current.isPending || result.current.isIdle).toBe(false))
    expect(queryClient.getMutationCache().getAll()).toHaveLength(1)

    unmount()
    await waitFor(() => expect(queryClient.getMutationCache().getAll()).toHaveLength(0))
  })
})
