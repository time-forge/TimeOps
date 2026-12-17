import { fireEvent, screen, waitFor } from "@testing-library/react"
import { describe, expect, it, vi } from "vitest"

import { TwoFactorScan } from "@/components/account/two-factor-scan"
import { twoFactorService } from "@/services/api/two-factor-service"
import { apiError, renderWithQuery } from "@/test/render"

const setup = { key: "ABCDEFGH", uri: "otpauth://totp/TimeOps:ada?secret=ABCDEFGH" }

function renderScan() {
  const on = { onEnabled: vi.fn(), onExpired: vi.fn(), onCancel: vi.fn() }
  renderWithQuery(<TwoFactorScan setup={setup} {...on} />)
  return on
}

function submit(code: string) {
  fireEvent.change(screen.getByLabelText(/Type the 6 digits/), { target: { value: code } })
  fireEvent.click(screen.getByRole("button", { name: "Turn on" }))
}

describe("TwoFactorScan", () => {
  it("sends the code without its spaces and hands over the recovery codes", async () => {
    const enable = vi.spyOn(twoFactorService, "enable").mockResolvedValue({ recoveryCodes: ["A"] })
    const { onEnabled } = renderScan()

    submit("123 456")

    await waitFor(() => expect(onEnabled).toHaveBeenCalledWith(["A"]))
    expect(enable.mock.calls[0][0]).toEqual({ code: "123456" })
  })

  it("does not send a code that is not 6 digits", async () => {
    const enable = vi.spyOn(twoFactorService, "enable")
    renderScan()

    submit("12345")

    expect(await screen.findByText("Enter the 6 digits shown in the app.")).toBeTruthy()
    expect(enable).not.toHaveBeenCalled()
  })

  it("shows a wrong code at the field and stays", async () => {
    vi.spyOn(twoFactorService, "enable").mockRejectedValue(apiError(400, "AUTH_WRONG_CODE"))
    const { onEnabled, onExpired } = renderScan()

    submit("123456")

    expect(await screen.findByText(/This code is not right/)).toBeTruthy()
    expect(onEnabled).not.toHaveBeenCalled()
    expect(onExpired).not.toHaveBeenCalled()
  })
})
