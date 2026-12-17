import { act, waitFor } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import {
  useBeginTwoFactorSetup,
  useDisableTwoFactor,
  useEnableTwoFactor,
  useReplaceRecoveryCodes,
} from "@/hooks/api/use-two-factor"
import { twoFactorService } from "@/services/api/two-factor-service"
import { renderHookWithQuery } from "@/test/render"

describe.each([
  { name: "useBeginTwoFactorSetup", hook: useBeginTwoFactorSetup, method: "beginSetup" },
  { name: "useEnableTwoFactor", hook: useEnableTwoFactor, method: "enable" },
  {
    name: "useReplaceRecoveryCodes",
    hook: useReplaceRecoveryCodes,
    method: "replaceRecoveryCodes",
  },
  { name: "useDisableTwoFactor", hook: useDisableTwoFactor, method: "disable" },
] as const)("$name", ({ hook, method }) => {
  it("drops the password, key and codes when the page is left", async () => {
    vi.spyOn(twoFactorService, method).mockResolvedValue({ key: "KEY" } as never)
    const { result, unmount, queryClient } = renderHookWithQuery(() => hook())

    act(() => result.current.mutate({ currentPassword: "typed password" } as never))
    await waitFor(() => expect(result.current.isSuccess).toBe(true))
    expect(queryClient.getMutationCache().getAll()).toHaveLength(1)

    unmount()
    await waitFor(() => expect(queryClient.getMutationCache().getAll()).toHaveLength(0))
  })
})
