import { render } from "@testing-library/react"
import { describe, expect, it } from "vitest"

import { Markdown } from "@/components/shared/markdown"

// docs/security.md SEC-54: a README comes from any chart repository. Raw HTML stays text, links reach only http(s),
// images only https: nothing in it can run script on TimeOps' origin.
const rendered = (text: string) => render(<Markdown text={text} />).container

describe("Markdown (hostile README)", () => {
  it.each([
    "<img src=x onerror=alert(1)>",
    "<script>alert(1)</script>",
    '<a href="javascript:alert(1)">x</a>',
    "<iframe src=https://evil.example></iframe>",
    '<svg onload="alert(1)"></svg>',
  ])("renders raw HTML %j as no element", (html) => {
    const container = rendered(`before\n\n${html}\n\nafter`)

    expect(container.querySelector("script, iframe, svg, img, [onerror], [onload]")).toBeNull()
    expect(container.querySelector("a")).toBeNull()
  })

  it.each([
    "javascript:alert(1)",
    "JaVaScRiPt:alert(1)",
    "data:text/html,<script>alert(1)</script>",
    "vbscript:msgbox(1)",
    "file:///etc/passwd",
  ])("drops a link to %j and keeps its text", (url) => {
    const container = rendered(`[click me](${url})`)

    expect(container.querySelector("a")).toBeNull()
    expect(container.textContent).toContain("click me")
  })

  it("keeps an https link, opened without a referrer", () => {
    const link = rendered("[docs](https://example.com/docs)").querySelector("a")

    expect(link?.getAttribute("href")).toBe("https://example.com/docs")
    expect(link?.getAttribute("rel")).toContain("noreferrer")
  })

  it.each([
    "javascript:alert(1)",
    "data:image/svg+xml,<svg onload=alert(1)>",
    "http://example.com/x.png",
  ])("drops an image from %j", (url) => {
    expect(rendered(`![x](${url})`).querySelector("img")).toBeNull()
  })
})
