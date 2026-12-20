import { describe, expect, it } from "vitest"

import { globalNav, visibleGlobalNav, type GlobalNavSection } from "@/config/navigation"

const labels = (sections: GlobalNavSection[]) => sections.map((s) => s.label)
const titles = (sections: GlobalNavSection[]) =>
  sections.flatMap((s) => s.items.map((i) => i.title))

describe("global navigation", () => {
  it("hides only the other runtime's section, shared pages stay", () => {
    const kubernetes = visibleGlobalNav("kubernetes", true)
    expect(labels(kubernetes)).not.toContain("Docker")
    expect(labels(kubernetes)).toContain("Kubernetes")
    expect(titles(kubernetes)).toContain("Domains")

    const docker = visibleGlobalNav("docker", true)
    expect(labels(docker)).toContain("Docker")
    expect(labels(docker)).not.toContain("Kubernetes")
    expect(titles(docker)).toContain("Domains")

    expect(labels(visibleGlobalNav("all", true))).toEqual(
      expect.arrayContaining(["Docker", "Kubernetes"])
    )
  })

  it("shows Administration to system admins only", () => {
    expect(labels(visibleGlobalNav("all", true))).toContain("Administration")
    expect(labels(visibleGlobalNav("all", false))).not.toContain("Administration")
  })

  it("folds only the sections opened less often", () => {
    expect(labels(globalNav.filter((s) => s.collapsible))).toEqual([
      "Configuration",
      "Administration",
    ])
  })

  it("never folds a runtime's section, and a folding section has a label and an icon to show", () => {
    for (const section of globalNav.filter((s) => s.collapsible)) {
      expect(section.runtime).toBeUndefined()
      expect(section.label).toBeTruthy()
      expect(section.icon).toBeTruthy()
    }
  })
})
