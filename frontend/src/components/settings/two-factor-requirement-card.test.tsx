import { fireEvent, screen, waitFor } from "@testing-library/react"
import { expect, it, vi } from "vitest"

import { TwoFactorRequirementCard } from "@/components/settings/two-factor-requirement-card"
import { twoFactorService } from "@/services/api/two-factor-service"
import { renderWithQuery } from "@/test/render"

it("saves a choice only once it is confirmed, with the token it was read with", async () => {
  vi.spyOn(twoFactorService, "getRequirement").mockResolvedValue({
    requiredFor: "nobody",
    changeToken: "old",
  })
  const save = vi
    .spyOn(twoFactorService, "updateRequirement")
    .mockResolvedValue({ requiredFor: "everyone", changeToken: "new" })
  renderWithQuery(<TwoFactorRequirementCard />)

  fireEvent.click(await screen.findByRole("radio", { name: "Everyone" }))
  expect(save).not.toHaveBeenCalled()
  fireEvent.click(await screen.findByRole("button", { name: "Save" }))

  await waitFor(() =>
    expect(screen.getByRole("radio", { name: "Everyone" }).getAttribute("aria-checked")).toBe(
      "true"
    )
  )
  expect(save.mock.calls[0][0]).toEqual({ requiredFor: "everyone", changeToken: "old" })
})
