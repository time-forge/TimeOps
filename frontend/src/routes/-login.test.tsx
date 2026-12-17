import { fireEvent, screen, waitFor } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { Route } from "@/routes/login"
import { authService, type CurrentUser } from "@/services/api/auth-service"
import { apiError, renderRoute } from "@/test/render"

const user = { email: "ada@example.com", roles: [] } as unknown as CurrentUser
const credentials = { email: "ada@example.com", password: "typed password", rememberMe: true }

// Set up, and nobody signed in: the guard's own "who am I" call fails like a 401.
const renderLogin = () =>
  renderRoute(Route, "/login", [[AUTH_QUERY_KEYS.UseGetSetupStatus(), { needsSetup: false }]])

async function typePassword() {
  fireEvent.change(await screen.findByLabelText("Email"), { target: { value: credentials.email } })
  fireEvent.change(screen.getByLabelText("Password"), { target: { value: credentials.password } })
  fireEvent.click(screen.getByRole("button", { name: "Sign in" }))
}

describe("login", () => {
  it("signs in with the password alone while two-factor is off", async () => {
    const login = vi.spyOn(authService, "login").mockResolvedValue(user)
    const { router } = renderLogin()

    await typePassword()

    await waitFor(() => expect(router.state.location.pathname).toBe("/"))
    expect(login.mock.calls.map(([request]) => request)).toEqual([credentials])
  })

  it("asks for a code after the right password and sends both", async () => {
    const login = vi
      .spyOn(authService, "login")
      .mockRejectedValueOnce(apiError(401, "AUTH_TWO_FACTOR_REQUIRED"))
      .mockResolvedValueOnce(user)
    const { router } = renderLogin()

    await typePassword()
    fireEvent.change(await screen.findByLabelText("Code from your app"), {
      target: { value: "123 456" },
    })
    fireEvent.click(screen.getByRole("button", { name: "Verify" }))

    await waitFor(() => expect(router.state.location.pathname).toBe("/"))
    expect(login.mock.calls[1][0]).toEqual({ ...credentials, code: "123456" })
  })

  it("stays at the password when it is wrong", async () => {
    vi.spyOn(authService, "login").mockRejectedValue(
      apiError(401, "AUTH_INVALID_CREDENTIALS", "Wrong email or password.")
    )
    renderLogin()

    await typePassword()

    expect(await screen.findByText("Wrong email or password.")).toBeTruthy()
    expect(screen.queryByLabelText("Code from your app")).toBeNull()
  })
})
