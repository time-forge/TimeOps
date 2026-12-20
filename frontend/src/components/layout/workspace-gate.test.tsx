import { screen } from "@testing-library/react"
import { afterEach, describe, expect, it, vi } from "vitest"

import type { Workspace } from "@/@types/models"
import { WorkspaceGate } from "@/components/layout/workspace-gate"
import { workspaceService } from "@/services/api/workspace-service"
import { renderWithQuery } from "@/test/render"

const ws = (slug: string) =>
  ({ id: `id-${slug}`, name: slug, slug, role: "admin" }) as unknown as Workspace

afterEach(() => vi.restoreAllMocks())

describe("WorkspaceGate", () => {
  it("shows the page for a workspace of the user", async () => {
    vi.spyOn(workspaceService, "getList").mockResolvedValue([ws("default"), ws("team-a")])
    renderWithQuery(<WorkspaceGate slug="team-a">the page</WorkspaceGate>)
    expect(await screen.findByText("the page")).toBeTruthy()
  })

  it("shows not found instead of the page for an unknown slug", async () => {
    vi.spyOn(workspaceService, "getList").mockResolvedValue([ws("default")])
    renderWithQuery(<WorkspaceGate slug="typo">the page</WorkspaceGate>)
    expect(await screen.findByText("Workspace not found")).toBeTruthy()
    expect(screen.queryByText("the page")).toBeNull()
    // Outside the workspace prefix: the default workspace.
    expect(screen.getByRole("link", { name: /default workspace/i }).getAttribute("href")).toBe("/")
  })

  it("shows the page without a slug", async () => {
    vi.spyOn(workspaceService, "getList").mockResolvedValue([ws("default")])
    renderWithQuery(<WorkspaceGate slug={undefined}>the page</WorkspaceGate>)
    expect(await screen.findByText("the page")).toBeTruthy()
  })
})
