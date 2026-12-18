import { render } from "@testing-library/react"
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest"

import { RunLog } from "./run-log"

/** What the run log hands to xterm: every line it writes (xterm itself is faked, jsdom has no canvas). */
const written: string[] = []
/** The options the run log gives xterm. */
let options: { linkHandler?: { allowNonHttpProtocols?: boolean } } | undefined

vi.mock("@xterm/xterm", () => ({
  Terminal: class {
    options: Record<string, unknown> = {}
    constructor(o: typeof options) {
      options = o
    }
    loadAddon() {}
    open() {}
    dispose() {}
    reset() {}
    writeln(text: string) {
      written.push(text)
    }
  },
}))
vi.mock("@xterm/addon-fit", () => ({
  FitAddon: class {
    fit() {}
  },
}))

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    disconnect() {}
    unobserve() {}
  } as unknown as typeof ResizeObserver
})

beforeEach(() => {
  written.length = 0
})

const show = (text: string) => {
  render(<RunLog lines={[{ seq: 1, stepId: null, text }]} steps={[]} />)
  return written.join("\n")
}

/* eslint-disable no-control-regex -- matching control characters is the point */
const COLOUR = /\x1b\[[0-9;:]*m/g
const CONTROL = /[\x00-\x08\x0b-\x1f\x7f-\x9f]/
/* eslint-enable no-control-regex */

/** Left after the colours are taken out: no escape, no C0 or C1 control character xterm would act on. */
const expectOnlyColours = (shown: string) => expect(shown.replace(COLOUR, "")).not.toMatch(CONTROL)

/** docs/security.md SEC-53: remote output in a read-only log keeps its colours and nothing else. */
describe("RunLog with hostile remote output", () => {
  it.each([
    ["clear screen, 7-bit CSI", "a\x1b[2Jb"],
    ["cursor up to rewrite a line, 7-bit CSI", "a\x1b[1Ab"],
    ["hyperlink, 7-bit OSC 8", "\x1b]8;;javascript:alert(1)\x07click\x1b]8;;\x07"],
    ["carriage return over the line", "ok\rFAILED"],
    ["save and restore the cursor", "\x1b7a\x1b8"],
    ["clear screen, 8-bit CSI", "a\x9b2Jb"],
    ["cursor up, 8-bit CSI", "a\x9b1Ab"],
    ["hyperlink, 8-bit OSC 8", "\x9d8;;javascript:alert(1)\x07click\x9d8;;\x07"],
    ["soft reset, CSI with an intermediate byte", "a\x1b[!pb"],
    ["cursor style, CSI with a space", "a\x1b[2 qb"],
    ["unterminated OSC that swallows the lines after it", "a\x1b]0;title"],
    ["device control string", "a\x1bPq#0;2;0;0;0\x1b\\b"],
  ])("drops %s", (_, text) => {
    expectOnlyColours(show(text))
  })

  it.each([
    ["basic colours", "\x1b[31mred\x1b[0m plain"],
    ["256 colours", "\x1b[38;5;208morange\x1b[0m"],
    ["true colour with colons", "\x1b[38:2::255:0:0mred\x1b[0m"],
    ["Vietnamese and emoji", "Đã cài xong 🚀"],
  ])("keeps %s", (_, text) => {
    expect(show(text)).toContain(text)
  })

  it("ends every line with a reset, so a colour or hidden text never reaches the next line", () => {
    render(
      <RunLog
        lines={[
          { seq: 1, stepId: null, text: "\x1b[8mhidden" },
          { seq: 2, stepId: null, text: "FAILED" },
        ]}
        steps={[]}
      />
    )

    expect(written).toHaveLength(2)
    for (const line of written) expect(line.endsWith("\x1b[0m")).toBe(true)
  })

  it("filters a step name too (runs stored before names were checked)", () => {
    const step = {
      id: "s1",
      sequence: 1,
      name: "Install\x1b[2J\x9b1A\x1b]8;;https://evil.example\x07docs",
    }
    render(<RunLog lines={[{ seq: 1, stepId: "s1", text: "ok" }]} steps={[step] as never} />)

    expectOnlyColours(written[0])
    expect(written[0]).toContain("Installdocs")
  })

  it("leaves xterm's allowNonHttpProtocols off", () => {
    show("ok")

    expect(options?.linkHandler?.allowNonHttpProtocols ?? false).toBe(false)
  })
})
