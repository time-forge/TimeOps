import * as fc from "fast-check"
import { describe, expect, it } from "vitest"

import { chartIconUrl, httpUrl } from "./chart"
import { safeRedirect } from "./redirect"
import { logLineForDisplay } from "./terminal-output"
import { workspaceHomeHref } from "./workspace-url"

/**
 * Property-based tests for the functions that stand between text from outside and the
 * browser: many random inputs per run, built from the pieces an attacker would use, against a rule that must always
 * hold. A failure prints the smallest input and the seed to repeat it.
 */
const RUNS = { numRuns: 5_000 }
const ORIGIN = "https://timeops.example"

/** Text made of the given pieces and arbitrary characters. */
const hostile = (...pieces: string[]) =>
  fc
    .array(fc.oneof(fc.constantFrom(...pieces), fc.string({ unit: "binary", maxLength: 3 })), {
      maxLength: 12,
    })
    .map((parts) => parts.join(""))

const urlText = hostile(
  ..."/ \\ : . @ ? # % \t \n \r".split(" "),
  " ",
  "//",
  "/./",
  "/../",
  "evil.com",
  "http:",
  "https://",
  "javascript:",
  "data:",
  "%2f",
  "\u0000",
  "\u202e"
)

describe("safeRedirect", () => {
  it("never leaves the origin, as the browser reads the address", async () => {
    await fc.assert(
      fc.property(
        fc.oneof(
          urlText,
          urlText.map((t) => `/${t}`)
        ),
        (value) => {
          const url = new URL(safeRedirect(value), ORIGIN)
          expect(url.origin).toBe(ORIGIN)
          expect(url.pathname).not.toMatch(/^\/\//) // "/.//evil.com": another host once the path is used alone
        }
      ),
      RUNS
    )
  })
})

describe("workspaceHomeHref", () => {
  it("is always a path of this origin", async () => {
    await fc.assert(
      fc.property(fc.oneof(urlText, fc.stringMatching(/^[a-z][a-z0-9-]{0,70}$/)), (slug) => {
        const href = workspaceHomeHref(slug)
        const url = new URL(href, ORIGIN)
        expect(url.origin).toBe(ORIGIN)
        expect(url.pathname).not.toMatch(/^\/\//)
        expect(href === "/" || /^\/w\/[a-z0-9-]+\/$/.test(href)).toBe(true)
      }),
      RUNS
    )
  })
})

describe("httpUrl and chartIconUrl", () => {
  it("only let http(s) through, as the browser reads the address", async () => {
    const protocol = (url: string) => (URL.canParse(url) ? new URL(url).protocol : "invalid")
    await fc.assert(
      fc.property(urlText, (value) => {
        const link = httpUrl(value)
        if (link !== undefined) expect(["http:", "https:", "invalid"]).toContain(protocol(link))
        const icon = chartIconUrl(value)
        if (icon !== undefined) expect(["https:", "invalid"]).toContain(protocol(icon))
      }),
      RUNS
    )
  })
})

describe("logLineForDisplay", () => {
  /* eslint-disable no-control-regex -- matching control characters is the point */
  const COLOUR = /\x1b\[[0-9;:]*m/g
  const CONTROL = /[\x00-\x08\x0b-\x1f\x7f-\x9f]/
  /* eslint-enable no-control-regex */
  const terminalText = hostile(
    "\x1b",
    "\x1b[",
    "\x1b]",
    "\x1bP",
    "\x9b",
    "\x9d",
    "\x9c",
    "\x07",
    "\\",
    "m",
    "31m",
    "2J",
    ";",
    "?",
    "$",
    "text"
  )

  it("leaves colours as the only control sequences", async () => {
    await fc.assert(
      fc.property(terminalText, (line) => {
        expect(logLineForDisplay(line).replace(COLOUR, "")).not.toMatch(CONTROL)
      }),
      RUNS
    )
  })

  it("changes nothing the second time: removing a sequence never joins the rest into a new one", async () => {
    await fc.assert(
      fc.property(terminalText, (line) => {
        const once = logLineForDisplay(line)
        expect(logLineForDisplay(once)).toBe(once)
      }),
      RUNS
    )
  })
})
