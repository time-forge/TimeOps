import { fireEvent, screen, waitFor } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { Route as AppRoute } from "@/routes/_app"
import { Route } from "@/routes/two-factor-setup"
import { authService, type CurrentUser } from "@/services/api/auth-service"
import { twoFactorService } from "@/services/api/two-factor-service"
import { apiError, renderRoute } from "@/test/render"

const me = (twoFactorSetupRequired: boolean): CurrentUser => ({
  id: "ada",
  email: "ada@example.com",
  roles: [],
  createdAt: "2026-12-17T00:00:00Z",
  twoFactorSetupRequired,
})
const setup = { key: "ABCDEFGH", uri: "otpauth://totp/TimeOps:ada?secret=ABCDEFGH" }

const renderSetup = (required = true) =>
  renderRoute(Route, "/two-factor-setup", [[AUTH_QUERY_KEYS.UseGetMe(), me(required)]])

async function scan() {
  fireEvent.change(await screen.findByLabelText("Your password"), { target: { value: "typed" } })
  fireEvent.click(screen.getByRole("button", { name: "Continue" }))
  fireEvent.change(await screen.findByLabelText(/Type the 6 digits/), {
    target: { value: "123456" },
  })
  fireEvent.click(screen.getByRole("button", { name: "Turn on" }))
}

describe("required two-factor setup", () => {
  it("lets the user go on only after the recovery codes were shown", async () => {
    vi.spyOn(twoFactorService, "beginSetup").mockResolvedValue(setup)
    vi.spyOn(twoFactorService, "enable").mockResolvedValue({ recoveryCodes: ["CODE-1"] })
    const { router, queryClient } = renderSetup()

    await scan()

    expect(await screen.findByText("CODE-1")).toBeTruthy()
    expect(router.state.location.pathname).toBe("/two-factor-setup")
    fireEvent.click(screen.getByRole("button", { name: "I have saved them" }))
    await waitFor(() => expect(router.state.location.pathname).toBe("/"))
    expect(queryClient.getQueryData(AUTH_QUERY_KEYS.UseGetMe())).toEqual(me(false))
  })

  it("starts again with the password when the QR code has expired", async () => {
    vi.spyOn(twoFactorService, "beginSetup").mockResolvedValue(setup)
    vi.spyOn(twoFactorService, "enable").mockRejectedValue(
      apiError(409, "AUTH_TWO_FACTOR_SETUP_EXPIRED", "This setup has expired.")
    )
    renderSetup()

    await scan()

    expect(await screen.findByText("This setup has expired.")).toBeTruthy()
    expect(screen.getByLabelText("Your password")).toBeTruthy()
  })

  it("offers to sign out instead", async () => {
    const logout = vi.spyOn(authService, "logout").mockResolvedValue()
    const { router } = renderSetup()

    fireEvent.click(await screen.findByRole("button", { name: "Sign out" }))

    await waitFor(() => expect(router.state.location.pathname).toBe("/login"))
    expect(logout).toHaveBeenCalled()
  })

  it("is not shown to a user who has nothing to set up", async () => {
    const { router } = renderSetup(false)

    await waitFor(() => expect(router.state.location.pathname).toBe("/"))
  })

  it("is where every app page sends the user until then", async () => {
    const { router } = renderRoute(AppRoute, "/servers", [
      [AUTH_QUERY_KEYS.UseGetSetupStatus(), { needsSetup: false }],
      [AUTH_QUERY_KEYS.UseGetMe(), me(true)],
    ])

    await waitFor(() => expect(router.state.location.pathname).toBe("/two-factor-setup"))
    expect(router.state.location.search).toEqual({ redirect: "/servers" })
  })
})
