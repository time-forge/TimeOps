import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import type { User } from "@/@types/models"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { USER_QUERY_KEYS } from "@/hooks/api/use-user"
import { Route } from "@/routes/_app/users/index"
import { userService } from "@/services/api/user-service"
import { renderRoute } from "@/test/render"

const user = (id: string, twoFactorEnabled: boolean): User => ({
  id,
  email: `${id}@example.com`,
  isSystemAdmin: id === "me",
  workspaces: [],
  createdAt: "2026-12-17T00:00:00Z",
  lockedAt: null,
  twoFactorEnabled,
})

const renderUsers = (users: User[]) =>
  renderRoute(Route, "/users", [
    [AUTH_QUERY_KEYS.UseGetMe(), { id: "me", email: "me@example.com", roles: ["system admin"] }],
    [USER_QUERY_KEYS.UseGetUserList, users],
  ])

const row = async (email: string) => (await screen.findByText(email)).closest("tr")!

describe("Users: reset two-factor", () => {
  it("is offered only for another user who has it on", async () => {
    renderUsers([user("me", true), user("on", true), user("off", false)])

    expect(within(await row("me@example.com")).getByText("2FA")).toBeTruthy()
    expect(within(await row("on@example.com")).getByText("2FA")).toBeTruthy()
    expect(within(await row("off@example.com")).queryByText("2FA")).toBeNull()
    expect(screen.getAllByRole("button", { name: /^Reset two-factor of/ })).toHaveLength(1)
    expect(screen.getByRole("button", { name: "Reset two-factor of on@example.com" })).toBeTruthy()
  })

  it("resets that user once it is confirmed", async () => {
    const reset = vi.spyOn(userService, "resetTwoFactor").mockResolvedValue({} as never)
    renderUsers([user("me", false), user("on", true)])

    fireEvent.click(
      await screen.findByRole("button", { name: "Reset two-factor of on@example.com" })
    )
    expect(reset).not.toHaveBeenCalled()
    fireEvent.click(await screen.findByRole("button", { name: "Reset two-factor" }))

    await waitFor(() => expect(reset.mock.calls.map(([id]) => id)).toEqual(["on"]))
    await waitFor(() =>
      expect(screen.queryByRole("button", { name: "Reset two-factor" })).toBeNull()
    )
  })
})
