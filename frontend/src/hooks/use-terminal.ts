import { useEffect, useState } from "react"

import type { TerminalCloseReason, TerminalOpenResponse } from "@/@types/models"
import type { TerminalHandle } from "@/components/terminal/terminal-view"
import { createHubConnection } from "@/lib/signalr"

const HUB = "/hubs/terminal"
const METHODS = { open: "Open", input: "Input", resize: "Resize", close: "Close" } as const
const EVENTS = { output: "TerminalOutput", closed: "TerminalClosed" } as const
const RESIZE_DEBOUNCE_MS = 150
/** Pastes are sent in pieces well below the hub's message limit (1 MiB; SignalR's default is 32 KB). */
const INPUT_CHUNK_CHARS = 8192

/** Splits text into pieces of at most `size` UTF-16 units without cutting a surrogate pair. */
function chunks(text: string, size: number): string[] {
  if (text.length <= size) return [text]
  const parts: string[] = []
  for (let start = 0; start < text.length;) {
    let end = Math.min(start + size, text.length)
    const last = text.charCodeAt(end - 1)
    if (end < text.length && last >= 0xd800 && last <= 0xdbff) end -= 1
    parts.push(text.slice(start, end))
    start = end
  }
  return parts
}

export type TerminalState =
  | { status: "connecting" }
  | { status: "connected" }
  | { status: "closed"; reason?: TerminalCloseReason; errorCode?: string; errorMessage?: string }

/**
 * One interactive shell on a server over /hubs/terminal. The session lives as long as this hook's effect: unmount
 * closes it, and a dropped connection ends it (the server closes sessions of a lost connection, so there is no
 * reattach). `reconnect()` opens a new session.
 */
export function useTerminal(
  workspaceId: string | undefined,
  serverId: string,
  view: TerminalHandle | null
) {
  const [state, setState] = useState<TerminalState>({ status: "connecting" })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!workspaceId || !view) return
    const { term, fit } = view
    const hub = createHubConnection(HUB)
    let sessionId: string | null = null
    let disposed = false
    let resizeTimer: ReturnType<typeof setTimeout> | undefined

    const end = (next: TerminalState) => {
      sessionId = null
      if (!disposed) setState(next)
    }

    term.reset()

    hub.on(EVENTS.output, (id: string, data: string) => {
      if (id === sessionId) term.write(data)
    })
    hub.on(EVENTS.closed, (id: string, reason: TerminalCloseReason) => {
      if (id === sessionId) end({ status: "closed", reason })
    })
    // The server closed this connection's sessions when it dropped; a reconnected hub has none.
    hub.onreconnecting(() => sessionId && end({ status: "closed", reason: "disconnected" }))
    hub.onclose(() => sessionId && end({ status: "closed", reason: "disconnected" }))

    // `send` keeps keystrokes in order without waiting for a round trip per key.
    const input = term.onData((data) => {
      const id = sessionId
      if (!id) return
      for (const part of chunks(data, INPUT_CHUNK_CHARS))
        hub.send(METHODS.input, id, part).catch(() => undefined)
    })
    const resize = term.onResize(({ cols, rows }) => {
      clearTimeout(resizeTimer)
      resizeTimer = setTimeout(() => {
        if (sessionId) hub.send(METHODS.resize, sessionId, cols, rows).catch(() => undefined)
      }, RESIZE_DEBOUNCE_MS)
    })

    const open = async () => {
      await hub.start()
      fit.fit()
      const opened = await hub.invoke<TerminalOpenResponse>(
        METHODS.open,
        workspaceId,
        serverId,
        term.cols,
        term.rows
      )
      if (disposed) {
        if (opened.sessionId)
          await hub.invoke(METHODS.close, opened.sessionId).catch(() => undefined)
        return
      }
      if (!opened.sessionId) {
        end({
          status: "closed",
          errorCode: opened.errorCode ?? undefined,
          errorMessage: opened.errorMessage ?? undefined,
        })
        return
      }
      sessionId = opened.sessionId
      setState({ status: "connected" })
      term.focus()
    }
    open().catch(() => end({ status: "closed", reason: "disconnected" }))

    return () => {
      disposed = true
      clearTimeout(resizeTimer)
      input.dispose()
      resize.dispose()
      const id = sessionId
      sessionId = null
      const closing = id ? hub.invoke(METHODS.close, id).catch(() => undefined) : Promise.resolve()
      void closing.finally(() => hub.stop())
    }
  }, [workspaceId, serverId, view, attempt])

  const reconnect = () => {
    setState({ status: "connecting" })
    setAttempt((n) => n + 1)
  }

  return { state, reconnect }
}
