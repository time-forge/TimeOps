import { fireEvent, screen } from "@testing-library/react"
import { expect, it, vi } from "vitest"

import type { WorkspaceVariable } from "@/@types/models"
import { VariablePicker } from "@/components/apps/variable-picker"
import { resolvedSecrets } from "@/lib/variable-group"
import { renderWithRouter } from "@/test/render"

const variable = (over: Partial<WorkspaceVariable>): WorkspaceVariable => ({
  id: crypto.randomUUID(),
  name: "API_URL",
  description: null,
  value: "https://a",
  createdAt: "2026-12-20T00:00:00Z",
  createdBy: "admin",
  updatedAt: null,
  updatedBy: null,
  usedBy: [],
  groupId: "default-id",
  groupName: "default",
  ...over,
})

async function open(variables: WorkspaceVariable[]) {
  const onInsert = vi.fn()
  renderWithRouter(<VariablePicker variables={variables} onInsert={onInsert} />)
  fireEvent.click(await screen.findByRole("button", { name: "Insert variable" }))
  await screen.findByRole("dialog")
  return onInsert
}

it("inserts ${{ vars.API_URL }}", async () => {
  const onInsert = await open([variable({})])

  fireEvent.click(screen.getByRole("button", { name: /API_URL/ }))

  expect(onInsert).toHaveBeenCalledWith("${{ vars.API_URL }}")
})

it("lists only the value of the last attached group", async () => {
  const all = [
    variable({ value: "https://prod", groupId: "prod-id", groupName: "production" }),
    variable({ value: "https://default" }),
    variable({ value: "https://other", groupId: "other-id", groupName: "other" }),
  ]
  await open(resolvedSecrets(all, ["default-id", "prod-id"]))

  expect(screen.getByText("https://prod")).toBeTruthy()
  expect(screen.getByText("production")).toBeTruthy()
  expect(screen.queryByText("https://default")).toBeNull()
  expect(screen.queryByText("https://other")).toBeNull()
})

it("searches by name, value and description", async () => {
  await open([
    variable({}),
    variable({ name: "LOG_LEVEL", value: "debug" }),
    variable({ name: "REGION", value: "eu", description: "Where the bucket lives" }),
  ])
  const search = (text: string) =>
    fireEvent.change(screen.getByPlaceholderText("Search variables..."), {
      target: { value: text },
    })
  const names = () => ["API_URL", "LOG_LEVEL", "REGION"].filter((n) => screen.queryByText(n))

  search("log_")
  expect(names()).toEqual(["LOG_LEVEL"])
  search("HTTPS://A")
  expect(names()).toEqual(["API_URL"])
  search("bucket")
  expect(names()).toEqual(["REGION"])
})
