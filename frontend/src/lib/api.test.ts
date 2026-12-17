import { expect, it, vi } from "vitest"

import { api, onTwoFactorSetupRequired } from "@/lib/api"
import { apiError } from "@/test/render"

it("reports only the refusal that asks for the two-factor setup, and still fails the call", async () => {
  const onRequired = vi.fn()
  onTwoFactorSetupRequired(onRequired)

  api.defaults.adapter = () => Promise.reject(apiError(403, "WORKSPACE_PERMISSION_REQUIRED"))
  await expect(api.get("/v1/workspaces")).rejects.toThrow()
  expect(onRequired).not.toHaveBeenCalled()

  api.defaults.adapter = () => Promise.reject(apiError(403, "AUTH_TWO_FACTOR_SETUP_REQUIRED"))
  await expect(api.get("/v1/workspaces")).rejects.toThrow()
  expect(onRequired).toHaveBeenCalledOnce()
})
