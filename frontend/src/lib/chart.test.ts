import { describe, expect, it } from "vitest"

import { chartIconUrl, httpUrl } from "@/lib/chart"

// docs/security.md SEC-54: addresses from chart metadata reach href / src only with an allowed scheme.
describe("httpUrl", () => {
  it.each([
    "javascript:alert(1)",
    " javascript:alert(1)",
    "JAVASCRIPT:alert(1)",
    "data:text/html,x",
    "vbscript:x",
    "file:///etc/passwd",
    "//evil.example",
    "",
  ])("refuses %j", (url) => expect(httpUrl(url)).toBeUndefined())

  it.each(["https://example.com", "http://example.com/a?b=c", "  https://example.com  "])(
    "keeps %j",
    (url) => expect(httpUrl(url)).toBe(url.trim())
  )
})

describe("chartIconUrl", () => {
  it.each([
    "http://example.com/icon.png",
    "data:image/svg+xml,<svg onload=alert(1)>",
    "javascript:alert(1)",
  ])("refuses %j", (url) => expect(chartIconUrl(url)).toBeUndefined())

  it("keeps https", () =>
    expect(chartIconUrl("https://example.com/icon.svg")).toBe("https://example.com/icon.svg"))
})
