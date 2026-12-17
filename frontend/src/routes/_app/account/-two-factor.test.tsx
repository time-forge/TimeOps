import { fireEvent, screen } from "@testing-library/react"
import { expect, it, vi } from "vitest"

import { Route } from "@/routes/_app/account/two-factor"
import { twoFactorService, type TwoFactorStatus } from "@/services/api/two-factor-service"
import { apiError, renderRoute } from "@/test/render"

it("asks for the password again when the QR code has expired", async () => {
  vi.spyOn(twoFactorService, "getStatus").mockResolvedValue({
    enabled: false,
    recoveryCodesLeft: 0,
  } as TwoFactorStatus)
  vi.spyOn(twoFactorService, "beginSetup").mockResolvedValue({
    key: "ABCDEFGH",
    uri: "otpauth://totp/TimeOps:ada?secret=ABCDEFGH",
  })
  vi.spyOn(twoFactorService, "enable").mockRejectedValue(
    apiError(409, "AUTH_TWO_FACTOR_SETUP_EXPIRED")
  )
  renderRoute(Route, "/account/two-factor")

  fireEvent.click(await screen.findByRole("button", { name: "Set up" }))
  fireEvent.change(screen.getByLabelText("Your password"), { target: { value: "typed password" } })
  fireEvent.click(screen.getByRole("button", { name: "Continue" }))
  fireEvent.change(await screen.findByLabelText(/Type the 6 digits/), {
    target: { value: "123456" },
  })
  fireEvent.click(screen.getByRole("button", { name: "Turn on" }))

  const password = await screen.findByLabelText<HTMLInputElement>("Your password")
  expect(password.value).toBe("")
  expect(screen.queryByText("ABCD EFGH")).toBeNull()
})

it("offers no way to turn it off while it is required", async () => {
  vi.spyOn(twoFactorService, "getStatus").mockResolvedValue({
    enabled: true,
    enabledAt: null,
    recoveryCodesLeft: 10,
    required: true,
  })
  renderRoute(Route, "/account/two-factor")

  expect(await screen.findByText(/is required for your account/)).toBeTruthy()
  expect(screen.queryByRole("button", { name: "Turn off" })).toBeNull()
  expect(screen.getByRole("button", { name: "Set up again" })).toBeTruthy()
})
