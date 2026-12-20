import { fireEvent, screen, waitFor, within } from "@testing-library/react"
import { beforeEach, expect, it, vi } from "vitest"

import type { VariableGroup, VariableUsage, WorkspaceVariable } from "@/@types/models"
import { Route } from "@/routes/_app/variables/index"
import { variableGroupService } from "@/services/api/variable-group-service"
import { variableService } from "@/services/api/variable-service"
import { workspaceService } from "@/services/api/workspace-service"
import { renderRoute } from "@/test/render"

const usage = (over: Partial<VariableUsage> = {}): VariableUsage => ({
  appId: "app-1",
  appName: "shop",
  runtime: "cluster",
  location: "k3s",
  appliedValue: "https://a.example.com",
  ...over,
})

const variable = (over: Partial<WorkspaceVariable> = {}): WorkspaceVariable => ({
  id: "var-1",
  name: "API_URL",
  description: null,
  value: "https://a.example.com",
  createdAt: "2026-12-20T00:00:00Z",
  createdBy: "admin",
  updatedAt: null,
  updatedBy: null,
  usedBy: [],
  groupId: "ws-1",
  groupName: "default",
  ...over,
})

const group = (id: string, name: string) =>
  ({
    id,
    name,
    isDefault: id === "ws-1",
    scopes: [],
    usedBy: [],
    secretCount: 0,
    variableCount: 1,
  }) as unknown as VariableGroup

beforeEach(() => {
  vi.restoreAllMocks()
  vi.spyOn(workspaceService, "getList").mockResolvedValue([{ id: "ws-1", name: "main" }] as never)
  vi.spyOn(variableGroupService, "getList").mockResolvedValue([
    group("ws-1", "default"),
    group("g-prod", "production"),
  ])
})

async function open(variables: WorkspaceVariable[], path = "/variables") {
  vi.spyOn(variableService, "getList").mockResolvedValue(variables)
  renderRoute(Route, path)
  await screen.findAllByText(variables[0].name)
}

const row = (name: string) => screen.getByText(name).closest("tr")!

it("shows each variable's value and group", async () => {
  await open([variable({ groupId: "g-prod", groupName: "production" })])

  expect(within(row("API_URL")).getByText("https://a.example.com")).toBeTruthy()
  expect(within(row("API_URL")).getByText("production")).toBeTruthy()
  expect(within(row("API_URL")).getByRole("button", { name: "Copy value of API_URL" })).toBeTruthy()
})

it("leaves groups to their own page (no Groups button)", async () => {
  await open([variable()])

  expect(screen.queryByRole("button", { name: "Groups" })).toBeNull()
})

it("filters by group", async () => {
  await open(
    [
      variable({ id: "v2", name: "LOG_LEVEL", groupId: "g-prod", groupName: "production" }),
      variable(),
    ],
    "/variables?group=g-prod"
  )

  expect(screen.queryByText("API_URL")).toBeNull()
})

it("counts applications whose applied value differs", async () => {
  await open([
    variable({
      usedBy: [
        usage(),
        usage({ appId: "app-2", appName: "never-applied", appliedValue: null }),
        usage({ appId: "app-3", appName: "old", appliedValue: "https://old" }),
      ],
    }),
  ])

  expect(screen.getByText("1 need apply")).toBeTruthy()
})

it("disables delete while the variable is in use and says why", async () => {
  await open([variable({ usedBy: [usage()] }), variable({ id: "v2", name: "FREE" })])

  const used = screen.getByRole<HTMLButtonElement>("button", { name: "Delete API_URL" })
  expect(used.disabled).toBe(true)
  expect(used.title).toBe("Used by shop: remove the references first.")
  expect(screen.getByRole<HTMLButtonElement>("button", { name: "Delete FREE" }).disabled).toBe(
    false
  )
})

it("saves, then applies only the Kubernetes applications left checked", async () => {
  await open([
    variable({
      usedBy: [
        usage(),
        usage({
          appId: "app-2",
          appName: "live",
          environment: { id: "e", name: "production", color: "red", protected: true } as never,
        }),
        usage({ appId: "dock-1", appName: "compose-app", runtime: "docker", location: "host-1" }),
      ],
    }),
  ])
  const update = vi.spyOn(variableService, "update").mockResolvedValue(variable())
  const apply = vi
    .spyOn(variableService, "apply")
    .mockResolvedValue([
      { appId: "app-1", appName: "shop", status: "started", runId: "run-1" },
    ] as never)

  fireEvent.click(screen.getByRole("button", { name: "Edit API_URL" }))
  fireEvent.change(await screen.findByLabelText("Value"), { target: { value: "https://b" } })

  const shop = await screen.findByRole("checkbox", { name: /shop/ })
  expect(shop.getAttribute("aria-checked")).toBe("true")
  expect(screen.getByRole("checkbox", { name: /live/ }).getAttribute("aria-checked")).toBe("false")
  expect(screen.queryByRole("checkbox", { name: /compose-app/ })).toBeNull()
  expect(screen.getByText("apply it from its page")).toBeTruthy()

  fireEvent.click(screen.getByRole("button", { name: "Save and apply (1)" }))
  await waitFor(() => expect(apply).toHaveBeenCalledWith("ws-1", "var-1", { appIds: ["app-1"] }))
  expect(update).toHaveBeenCalledWith("ws-1", "var-1", { value: "https://b", description: null })
  expect(await screen.findByText("Applying API_URL")).toBeTruthy()
})

it("saves a description alone without applying or sending the value", async () => {
  await open([variable({ usedBy: [usage()] })])
  const update = vi.spyOn(variableService, "update").mockResolvedValue(variable())
  const apply = vi.spyOn(variableService, "apply")

  fireEvent.click(screen.getByRole("button", { name: "Edit API_URL" }))
  fireEvent.change(await screen.findByLabelText("Description"), { target: { value: "The API" } })
  fireEvent.click(screen.getByRole("button", { name: "Save" }))

  await waitFor(() =>
    expect(update).toHaveBeenCalledWith("ws-1", "var-1", { value: null, description: "The API" })
  )
  expect(apply).not.toHaveBeenCalled()
})

it("shows a value with markup as text", async () => {
  const value = "<img src=x onerror=alert(1)>"
  await open([variable({ value })])

  expect(screen.getByText(value)).toBeTruthy()
  expect(document.querySelector("img[src=x]")).toBeNull()
})
