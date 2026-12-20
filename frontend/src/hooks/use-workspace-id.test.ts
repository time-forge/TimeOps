import { describe, expect, it } from "vitest"

import type { Workspace } from "@/@types/models"
import { selectWorkspace } from "@/hooks/use-workspace-id"

const ws = (slug: string): Workspace =>
  ({ id: `id-${slug}`, name: slug, slug, role: "admin" }) as unknown as Workspace

describe("selectWorkspace", () => {
  const list = [ws("team-a"), ws("default"), ws("team-b")]

  it("takes the workspace the address names", () => {
    expect(selectWorkspace(list, "team-b")?.slug).toBe("team-b")
  })

  it("never falls back to the default workspace for an unknown slug", () => {
    expect(selectWorkspace(list, "typo")).toBeUndefined()
  })

  it("takes the default workspace without a slug", () => {
    expect(selectWorkspace(list, undefined)?.slug).toBe("default")
  })

  it("takes the first one without a slug when there is no default", () => {
    expect(selectWorkspace([ws("team-a"), ws("team-b")], undefined)?.slug).toBe("team-a")
  })

  it("is undefined while the list loads", () => {
    expect(selectWorkspace(undefined, "team-a")).toBeUndefined()
    expect(selectWorkspace(undefined, undefined)).toBeUndefined()
  })
})
