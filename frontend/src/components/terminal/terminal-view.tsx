import { useEffect, useRef } from "react"
import { FitAddon } from "@xterm/addon-fit"
import { Terminal } from "@xterm/xterm"
import "@xterm/xterm/css/xterm.css"

export type TerminalHandle = { term: Terminal; fit: FitAddon }

const THEME = {
  background: "#09090b",
  foreground: "#e4e4e7",
  cursor: "#e4e4e7",
  selectionBackground: "#3f3f46",
}

/**
 * Interactive xterm.js view that fills its parent and refits on resize. Output is written as-is: it is the user's own
 * shell (unlike the read-only run log, which strips control sequences). Reusable by a cluster pod shell later.
 */
export function TerminalView({ onReady }: { onReady: (handle: TerminalHandle | null) => void }) {
  const host = useRef<HTMLDivElement>(null)
  const ready = useRef(onReady)

  useEffect(() => {
    ready.current = onReady
  }, [onReady])

  useEffect(() => {
    const term = new Terminal({
      cursorBlink: true,
      fontSize: 13,
      fontFamily: "ui-monospace, SFMono-Regular, Menlo, monospace",
      scrollback: 10000,
      theme: THEME,
    })
    const fit = new FitAddon()
    term.loadAddon(fit)
    term.open(host.current!)
    fit.fit()
    const observer = new ResizeObserver(() => fit.fit())
    observer.observe(host.current!)
    ready.current({ term, fit })
    return () => {
      observer.disconnect()
      ready.current(null)
      term.dispose()
    }
  }, [])

  return <div ref={host} className="h-full min-h-0 w-full" />
}
