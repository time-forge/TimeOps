import { describe, expect, it } from "vitest"

import { safeRedirect } from "./redirect"

/** The login page must not be an open redirect (.claude/rules/secure-coding.md "Browser"). */
describe("safeRedirect", () => {
  it.each(["/", "/runs?x=1", "/apps/a%2Fb#log", "/search?q=a b", "/runs?next=//evil.com", "/a//b"])(
    "follows %j",
    (path) => {
      expect(safeRedirect(path)).toBe(path)
    }
  )

  it.each([
    ["another site", "https://evil.com"],
    ["protocol-relative", "//evil.com"],
    ["backslash, read as a slash", "/\\evil.com"],
    ["tab, removed by the browser", "/\t/evil.com"],
    ["line feed, removed by the browser", "/\n/evil.com"],
    ["carriage return and backslash", "/\r\\evil.com"],
    ["dot segment before the double slash", "/.//evil.com"],
    ["parent segment before the double slash", "/x/..//evil.com"],
    ["script", "javascript:alert(1)"],
    ["no leading slash", "runs"],
    ["empty", ""],
    ["not a string", 42],
    ["missing", undefined],
  ])("refuses %s", (_, value) => {
    expect(safeRedirect(value)).toBe("/")
  })
})
