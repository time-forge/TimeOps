import { describe, expect, it } from "vitest"

import { releaseUrl, versionLabel } from "@/lib/version"

describe("versionLabel", () => {
  it("prefixes a release with v", () => {
    expect(versionLabel({ number: "1.2.3", commit: "abc1234def" })).toBe("v1.2.3")
    expect(versionLabel({ number: "0.1.0-dev.5", commit: null })).toBe("v0.1.0-dev.5")
  })

  it("names a build outside a release dev, with the short commit when known", () => {
    expect(versionLabel({ number: "0.0.0-dev", commit: "abc1234def" })).toBe("dev · abc1234")
    expect(versionLabel({ number: "0.0.0-dev", commit: null })).toBe("dev")
  })
})

describe("releaseUrl", () => {
  it("points a release to its GitHub release page", () => {
    expect(releaseUrl("0.1.0-dev.5")).toBe(
      "https://github.com/time-forge/TimeOps/releases/tag/v0.1.0-dev.5"
    )
  })

  it("has no page for a build outside a release", () => {
    expect(releaseUrl("0.0.0-dev")).toBeNull()
  })

  it("links nothing that is not a version", () => {
    for (const value of [
      "",
      "../../evil",
      "1.2.3/../../x",
      "javascript:alert(1)",
      "1.2.3 x",
      "1.2.3\n",
    ])
      expect(releaseUrl(value)).toBeNull()
  })
})
