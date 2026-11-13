import { useEffect, useRef } from "react"
import { FitAddon } from "@xterm/addon-fit"
import { Terminal, type ITheme } from "@xterm/xterm"
import "@xterm/xterm/css/xterm.css"

import type { RunLogLine, RunStep } from "@/@types/models"
import type { Theme } from "@/lib/theme"
import { useThemeStore } from "@/store/theme"

const CYAN = "\x1b[36m"
const DIM = "\x1b[2m"
const RESET = "\x1b[0m"
const MASKED = "****"
const FONT = '"JetBrains Mono Variable", ui-monospace, SFMono-Regular, Menlo, monospace'

/**
 * Log colours per app theme (xterm needs concrete colours, not CSS tokens). Transparent background: the card shows
 * through. ANSI colours are darker on light so remote output (yellow, cyan, …) stays readable on white.
 */
const LOG_THEMES: Record<Theme, ITheme> = {
  dark: {
    background: "#00000000",
    foreground: "#e2e8f0",
    cursor: "#e2e8f0",
    selectionBackground: "#7c3aed55",
    black: "#1e293b",
    red: "#fb7185",
    green: "#34d399",
    yellow: "#fbbf24",
    blue: "#60a5fa",
    magenta: "#c084fc",
    cyan: "#22d3ee",
    white: "#e2e8f0",
    brightBlack: "#64748b",
    brightRed: "#fda4af",
    brightGreen: "#6ee7b7",
    brightYellow: "#fcd34d",
    brightBlue: "#93c5fd",
    brightMagenta: "#d8b4fe",
    brightCyan: "#67e8f9",
    brightWhite: "#f8fafc",
  },
  light: {
    background: "#00000000",
    foreground: "#0f172a",
    cursor: "#0f172a",
    selectionBackground: "#7c3aed33",
    black: "#0f172a",
    red: "#be123c",
    green: "#047857",
    yellow: "#b45309",
    blue: "#1d4ed8",
    magenta: "#7e22ce",
    cyan: "#0e7490",
    white: "#475569",
    brightBlack: "#64748b",
    brightRed: "#e11d48",
    brightGreen: "#059669",
    brightYellow: "#d97706",
    brightBlue: "#2563eb",
    brightMagenta: "#9333ea",
    brightCyan: "#0891b2",
    brightWhite: "#1e293b",
  },
}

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
  const theme = useThemeStore((s) => s.theme)

  useEffect(() => {
    const term = new Terminal({
      convertEol: true,
      disableStdin: true,
      fontSize: 12,
      fontFamily: FONT,
      scrollback: 20000,
      theme: LOG_THEMES[useThemeStore.getState().theme],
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

  // Switching the app theme recolours the log in place (the text stays).
  useEffect(() => {
    if (terminal.current) terminal.current.options.theme = LOG_THEMES[theme]
  }, [theme])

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

  return <div ref={host} className="run-log h-full min-h-80 w-full" />
}
