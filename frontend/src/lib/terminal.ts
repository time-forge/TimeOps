import type { TerminalCloseReason } from "@/@types/models"
import type { TerminalState } from "@/hooks/use-terminal"

/** Why a terminal session ended, in words (server terminal page and pod shell panel). */
export const TERMINAL_REASON_TEXT: Record<TerminalCloseReason, string> = {
  exited: "The shell exited.",
  closed: "Session closed.",
  disconnected: "The connection to TimeOps was interrupted.",
  idle: "Closed after a period without input.",
  signed_out: "You signed out or changed your password.",
  connection_lost: "The connection was lost.",
}

export const TERMINAL_STATE_LABEL: Record<TerminalState["status"], { label: string; dot: string }> =
  {
    connecting: { label: "Connecting", dot: "bg-muted-foreground animate-pulse" },
    connected: { label: "Connected", dot: "bg-success" },
    closed: { label: "Closed", dot: "bg-destructive" },
  }

export function terminalClosedMessage(state: Extract<TerminalState, { status: "closed" }>): string {
  return (
    state.errorMessage ?? (state.reason ? TERMINAL_REASON_TEXT[state.reason] : "Session closed.")
  )
}
