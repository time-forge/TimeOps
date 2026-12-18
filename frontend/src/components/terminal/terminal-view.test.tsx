import { render, waitFor } from "@testing-library/react"
import type { ILinkProvider, Terminal } from "@xterm/xterm"
import { beforeAll, describe, expect, it, vi } from "vitest"

import { TerminalView, type TerminalHandle } from "./terminal-view"

// jsdom has no canvas; xterm asks for one when it loads (colours) and when it renders. Before the imports run.
vi.hoisted(() => {
  HTMLCanvasElement.prototype.getContext = (() =>
    null) as unknown as HTMLCanvasElement["getContext"]
})

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    disconnect() {}
    unobserve() {}
  } as unknown as typeof ResizeObserver
  // jsdom has no media queries; xterm only reads them for the pixel ratio.
  window.matchMedia ??= ((query: string) => ({
    matches: false,
    media: query,
    addListener() {},
    removeListener() {},
    addEventListener() {},
    removeEventListener() {},
  })) as unknown as typeof window.matchMedia
})

/** The real xterm of a mounted TerminalView (not faked: the test is about what xterm itself does). */
async function mountTerminal() {
  let handle: TerminalHandle | null = null
  render(<TerminalView onReady={(h) => (handle = h ?? handle)} />)
  await waitFor(() => expect(handle).not.toBeNull())
  return handle!.term
}

const write = (term: Terminal, data: string) => new Promise<void>((done) => term.write(data, done))

/** xterm's own OSC 8 link provider (internal: the public API offers no way to ask it for the links of a line). */
function oscLinksOn(term: Terminal, line: number) {
  const core = (
    term as unknown as { _core: { _linkProviderService: { linkProviders: ILinkProvider[] } } }
  )._core
  const [osc] = core._linkProviderService.linkProviders
  return new Promise<string[]>((done) =>
    osc.provideLinks(line, (links) => done((links ?? []).map((l) => l.text)))
  )
}

const link = (uri: string, text: string) => `\x1b]8;;${uri}\x07${text}\x1b]8;;\x07`

/**
 * docs/security.md SEC-53: the interactive terminal writes a server's output as it is, so a file the user prints may
 * carry OSC 8 links. xterm.js ignores every link that is not http(s) as long as no `linkHandler` allows other protocols;
 * these tests fail if a `linkHandler` turns that on, or an xterm upgrade changes it.
 */
describe("TerminalView links", () => {
  it("leaves allowNonHttpProtocols off", async () => {
    const term = await mountTerminal()

    expect(term.options.linkHandler?.allowNonHttpProtocols ?? false).toBe(false)
  })

  it.each([
    "javascript:alert(document.cookie)",
    "data:text/html,<script>alert(1)</script>",
    "file:///etc/passwd",
    "vbscript:msgbox(1)",
    "not a url",
  ])("shows no link to %s", async (uri) => {
    const term = await mountTerminal()

    await write(term, link(uri, "docs"))

    expect(await oscLinksOn(term, 1)).toEqual([])
  })

  it("shows an https link", async () => {
    const term = await mountTerminal()

    await write(term, link("https://example.com/docs", "docs"))

    expect(await oscLinksOn(term, 1)).toEqual(["https://example.com/docs"])
  })
})
