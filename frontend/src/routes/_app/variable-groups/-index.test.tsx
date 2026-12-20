import { fireEvent, screen, within } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { VariableGroup } from "@/@types/models"
import { Route } from "@/routes/_app/variable-groups/index"
import { variableGroupService } from "@/services/api/variable-group-service"
import { workspaceService } from "@/services/api/workspace-service"
import { renderRoute } from "@/test/render"

const group = (over: Partial<VariableGroup> = {}): VariableGroup =>
  ({
    id: "ws-1",
    name: "default",
    description: null,
    provider: "timeops",
    isDefault: true,
    scopes: [],
    secretCount: 0,
    variableCount: 0,
    usedBy: [],
    createdAt: "2026-12-20T00:00:00Z",
    createdBy: "admin",
    updatedAt: null,
    updatedBy: null,
    ...over,
  }) as VariableGroup

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([{ id: "ws-1", name: "main" }] as never)
})

async function open(groups: VariableGroup[]) {
  vi.spyOn(variableGroupService, "getList").mockResolvedValue(groups)
  renderRoute(Route, "/variable-groups")
  await screen.findAllByText(groups[0].name)
}

/** The row whose first cell holds the group's name (the default group also has a "default" badge). */
const row = (name: string) => screen.getAllByText(name)[0].closest("tr")!

it("lists each group with its counts, scopes and the applications attaching it", async () => {
  await open([
    group(),
    group({
      id: "g-prod",
      name: "production",
      isDefault: false,
      description: "Prod values",
      variableCount: 3,
      secretCount: 2,
      scopes: [{ clusterId: "c-1", clusterName: "k3s", namespacePattern: "prod-*" }],
      usedBy: [{ appId: "app-1", appName: "shop", namespace: "prod-shop", clusterName: "k3s" }],
    }),
  ])

  const prod = within(row("production"))
  expect(prod.getByText("Prod values")).toBeTruthy()
  expect(prod.getByRole("link", { name: "3 variables in production" }).getAttribute("href")).toBe(
    "/variables?group=g-prod"
  )
  expect(prod.getByRole("link", { name: "2 secrets in production" }).getAttribute("href")).toBe(
    "/secrets?group=g-prod"
  )
  expect(prod.getByText("k3s / prod-*")).toBeTruthy()
  expect(prod.getByRole("link", { name: "shop" })).toBeTruthy()
  expect(within(row("default")).getByText("Anywhere")).toBeTruthy()
})

it("disables delete with the reason while a group is default, holds values or is attached", async () => {
  await open([
    group(),
    group({ id: "g-full", name: "full", isDefault: false, variableCount: 1 }),
    group({ id: "g-empty", name: "empty", isDefault: false }),
  ])

  expect(
    within(row("default")).getByRole("button", { name: "The default group cannot be deleted." })
  ).toHaveProperty("disabled", true)
  expect(
    within(row("full")).getByRole("button", { name: /Holds 1 variable\(s\) and 0 secret\(s\)/ })
  ).toHaveProperty("disabled", true)
  expect(within(row("empty")).getByRole("button", { name: "Delete empty" })).toHaveProperty(
    "disabled",
    false
  )
})

it("opens the new group dialog", async () => {
  await open([group()])

  fireEvent.click(screen.getByRole("button", { name: "New group" }))

  expect(await screen.findByRole("dialog")).toBeTruthy()
})
