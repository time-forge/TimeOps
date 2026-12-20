import { describe, expect, it } from "vitest"

import {
  isWorkspaceSlug,
  workspaceBasepath,
  workspaceHomeHref,
  withWorkspace,
  workspaceSlugFromPath,
} from "@/lib/workspace-url"

describe("workspaceSlugFromPath", () => {
  it.each(["/w/team-a", "/w/team-a/", "/w/team-a/servers/x", "/w/team-a?tab=1"])(
    "reads the slug of %s",
    (path) => expect(workspaceSlugFromPath(path.split("?")[0])).toBe("team-a")
  )

  it.each([
    "/",
    "/servers",
    "/w",
    "/w/",
    "/w/Team",
    "/w/1a",
    "/w/a-",
    "/w/../x",
    "/w/a%2Fb",
    "/w/a_b",
    "/wx/a",
    "/x/w/a",
    "//w/a",
  ])("finds no slug in %s", (path) => expect(workspaceSlugFromPath(path)).toBeUndefined())

  it("accepts the longest slug the Api allows and refuses one more", () => {
    const longest = "a".repeat(63)
    expect(workspaceSlugFromPath(`/w/${longest}`)).toBe(longest)
    expect(workspaceSlugFromPath(`/w/${longest}a`)).toBeUndefined()
  })
})

describe("workspaceBasepath", () => {
  it("is the prefix for a slug and the root without one", () => {
    expect(workspaceBasepath("team-a")).toBe("/w/team-a")
    expect(workspaceBasepath(undefined)).toBe("/")
  })
})

describe("isWorkspaceSlug", () => {
  it.each(["a", "team-a", "a1", "a".repeat(63)])("accepts %s", (value) =>
    expect(isWorkspaceSlug(value)).toBe(true)
  )
  it.each(["", "A", "1a", "a-", "a_b", "a/b", "..", "a\n", "a".repeat(64), " a"])(
    "refuses %j",
    (value) => expect(isWorkspaceSlug(value)).toBe(false)
  )
})

describe("workspaceHomeHref", () => {
  it("is the workspace's Overview for a slug", () => {
    expect(workspaceHomeHref("team-a")).toBe("/w/team-a/")
  })
  it.each(["", "//evil.com", "/../x", "Team", "a/../../b", "javascript:alert(1)"])(
    "goes to the root for %j",
    (value) => expect(workspaceHomeHref(value)).toBe("/")
  )
})

describe("withWorkspace", () => {
  it("puts the workspace in front of the page's address, query and hash kept", () => {
    expect(withWorkspace("default", "/servers?status=ready#x")).toBe(
      "/w/default/servers?status=ready#x"
    )
    expect(withWorkspace("team-a", "/")).toBe("/w/team-a/")
  })
  it.each(["", "Team", "//evil.com", "a/../b"])("refuses %j as a slug", (slug) =>
    expect(withWorkspace(slug, "/servers")).toBeUndefined()
  )
  it.each(["servers", "//evil.com/x", "https://evil.com"])("refuses %j as a page address", (href) =>
    expect(withWorkspace("default", href)).toBeUndefined()
  )
})
