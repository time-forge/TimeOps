import { useEffect, useRef } from "react"
import { FitAddon } from "@xterm/addon-fit"
import { Terminal } from "@xterm/xterm"
import "@xterm/xterm/css/xterm.css"

import type { RunLogLine, RunStep } from "@/@types/models"

const CYAN = "\x1b[36m"
const DIM = "\x1b[2m"
const RESET = "\x1b[0m"
const MASKED = "****"

/**
 * Remote output may contain terminal control sequences. Colours (SGR, `ESC[…m`) are kept; every other escape
 * (cursor moves, clear screen, OSC title/hyperlinks, …) and stray control characters are removed so a server cannot
 * rewrite or fake earlier lines.
 */
/* eslint-disable no-control-regex -- matching control characters is the point */
const UNSAFE =
  /\x1b\[[0-9;?]*[A-Za-ln-z]|\x1b\][^\x07\x1b]*(\x07|\x1b\\)|\x1b[^[\]]|[\x00-\x08\x0b-\x1a\x1c-\x1f\x7f]/g
/* eslint-enable no-control-regex */
const sanitize = (text: string) => text.replace(UNSAFE, "")

/** Read-only terminal following a run's log; a header line marks each step. Rewrites itself if a line arrives late. */
export function RunLog({ lines, steps }: { lines: RunLogLine[]; steps: RunStep[] }) {
  const host = useRef<HTMLDivElement>(null)
  const terminal = useRef<Terminal | null>(null)
  const written = useRef<number[]>([])
  const lastStep = useRef<string | null | undefined>(undefined)
  const stepNames = useRef(new Map<string, string>())

  useEffect(() => {
    const term = new Terminal({
      convertEol: true,
      disableStdin: true,
      fontSize: 12,
      fontFamily: "ui-monospace, SFMono-Regular, Menlo, monospace",
      scrollback: 20000,
      theme: { background: "#00000000" },
      allowTransparency: true,
    })
    const fit = new FitAddon()
    term.loadAddon(fit)
    term.open(host.current!)
    fit.fit()
    const observer = new ResizeObserver(() => fit.fit())
    observer.observe(host.current!)
    terminal.current = term
    written.current = []
    lastStep.current = undefined
    return () => {
      observer.disconnect()
      term.dispose()
      terminal.current = null
    }
  }, [])

  useEffect(() => {
    for (const step of steps) stepNames.current.set(step.id, `${step.sequence}. ${step.name}`)
  }, [steps])

  useEffect(() => {
    const term = terminal.current
    if (!term) return
    // Append-only while the already written lines are still the prefix; otherwise (a late line) redraw everything.
    const prefixIntact = written.current.every((seq, i) => lines[i]?.seq === seq)
    if (!prefixIntact) {
      term.reset()
      written.current = []
      lastStep.current = undefined
    }
    for (const line of lines.slice(written.current.length)) {
      if (line.stepId !== lastStep.current) {
        lastStep.current = line.stepId
        const name = line.stepId ? stepNames.current.get(line.stepId) : undefined
        if (name) term.writeln(`${CYAN}▶ ${name}${RESET}`)
      }
      const text = sanitize(line.text)
      term.writeln(text.startsWith(MASKED) ? `${DIM}${text}${RESET}` : text)
      written.current.push(line.seq)
    }
  }, [lines])

  return <div ref={host} className="h-full min-h-80 w-full" />
}
