import { screen } from "@testing-library/react"
import { expect, it, vi } from "vitest"

import type { SecurityRule } from "@/@types/models"
import { SecurityRulesCard } from "@/components/security-rules/security-rules-card"
import { securityRuleService } from "@/services/api/security-rule-service"
import { renderWithRouter } from "@/test/render"

const rule = (kind: SecurityRule["kind"], name: string): SecurityRule => ({
  id: name,
  name,
  isSystem: false,
  kind,
  action: "block",
  enabled: true,
  conditions: [[{ field: "path", operator: "in", values: ["/mcp"] }]],
  rateLimit: kind === "rate_limit" ? { permitLimit: 20, windowSeconds: 60 } : null,
  changeToken: "t",
  createdBy: "ada",
  createdAt: "2026-12-17T00:00:00Z",
  updatedBy: null,
  updatedAt: null,
})

it("lists and counts only the rules of its kind", async () => {
  vi.spyOn(securityRuleService, "getList").mockResolvedValue({
    rulesEnabled: true,
    clientIp: null,
    items: [rule("rate_limit", "Builds"), rule("custom", "Agents")],
  })
  renderWithRouter(<SecurityRulesCard kind="custom" />)

  expect(await screen.findByText("Agents")).toBeTruthy()
  expect(screen.queryByText("Builds")).toBeNull()
  expect(screen.getByText("1/50 rules")).toBeTruthy()
  expect(screen.getByText("Path equals /mcp")).toBeTruthy()
  expect(document.querySelector('a[href="/settings/security-rules/new?kind=custom"]')).toBeTruthy()
})
