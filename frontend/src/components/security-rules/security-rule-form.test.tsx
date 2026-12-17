import { fireEvent, screen, waitFor } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { SecurityRule } from "@/@types/models"
import { SecurityRuleForm } from "@/components/security-rules/security-rule-form"
import { Route } from "@/routes/_app/settings_/security-rules/new"
import { AUTH_QUERY_KEYS } from "@/hooks/api/use-auth"
import { SYSTEM_ADMIN_ROLE } from "@/lib/api-token"
import { securityRuleService } from "@/services/api/security-rule-service"
import { apiError, renderRoute, renderWithRouter } from "@/test/render"

const OWN = "203.0.113.7"
const admin = {
  id: "ada",
  email: "ada@example.com",
  roles: [SYSTEM_ADMIN_ROLE],
  createdAt: "2026-12-17T00:00:00Z",
  twoFactorSetupRequired: false,
}
const openForm = (kind: string) =>
  renderRoute(Route, `/settings/security-rules/new?kind=${kind}`, [
    [AUTH_QUERY_KEYS.UseGetMe(), admin],
  ])

beforeEach(() => {
  vi.spyOn(securityRuleService, "getList").mockResolvedValue({
    rulesEnabled: true,
    clientIp: OWN,
    items: [],
  })
})

it("creates a custom rule on the address, without a number of requests", async () => {
  const create = vi
    .spyOn(securityRuleService, "create")
    .mockResolvedValue({ name: "Office" } as SecurityRule)
  openForm("custom")

  fireEvent.change(await screen.findByLabelText("Rule name"), { target: { value: "Office" } })
  fireEvent.change(screen.getByLabelText("Value"), { target: { value: `${OWN}, 10.8.0.0/24` } })
  expect(await screen.findByText(OWN)).toBeTruthy() // the user's own address, to compare
  expect(screen.queryByLabelText("Requests")).toBeNull()
  fireEvent.click(screen.getByRole("button", { name: "Create rule" }))

  await waitFor(() => expect(create).toHaveBeenCalled())
  expect(create.mock.calls[0][0]).toEqual({
    name: "Office",
    kind: "custom",
    action: "log",
    enabled: true,
    conditions: [[{ field: "client_ip", operator: "in", values: [OWN, "10.8.0.0/24"] }]],
    rateLimit: null,
  })
})

it("keeps the form and says why when the rule would block its author", async () => {
  vi.spyOn(securityRuleService, "create").mockRejectedValue(
    apiError(409, "SECURITY_RULE_BLOCKS_YOU", "This rule would block you.")
  )
  openForm("custom")

  fireEvent.change(await screen.findByLabelText("Rule name"), { target: { value: "Office" } })
  fireEvent.change(screen.getByLabelText("Value"), { target: { value: OWN } })
  fireEvent.click(screen.getByRole("button", { name: "Create rule" }))

  expect(await screen.findByText("This rule would block you.")).toBeTruthy()
  expect(screen.getByLabelText("Rule name")).toHaveProperty("value", "Office")
})

it("asks a rate limit for its number and does not offer the address", async () => {
  openForm("rate_limit")

  expect(await screen.findByLabelText("Requests")).toBeTruthy()
  fireEvent.click(screen.getByRole("combobox", { name: "Field" }))

  const fields = (await screen.findAllByRole("option")).map((option) => option.textContent)
  expect(fields).toEqual(["Path", "Method"])
})

it("names the address of a rate limit saved before, so it can be removed", async () => {
  const old = {
    id: "old",
    name: "Old",
    isSystem: false,
    kind: "rate_limit",
    action: "log",
    enabled: true,
    conditions: [[{ field: "client_ip", operator: "in", values: ["10.0.0.0/8"] }]],
    rateLimit: { permitLimit: 60, windowSeconds: 60 },
  } as unknown as SecurityRule
  renderWithRouter(<SecurityRuleForm kind="rate_limit" rule={old} />)

  expect((await screen.findByRole("combobox", { name: "Field" })).textContent).toContain(
    "Client IP"
  )
})
