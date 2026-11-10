// Terminal hub contract (/hubs/terminal). SignalR payloads are not in the OpenAPI document, so these mirror
// TimeOps.Contracts.Terminal and TimeOps.Application.Features.Terminal.TerminalCloseReasons by hand (docs/api/terminal.md).

export type TerminalOpenResponse = {
  sessionId: string | null
  errorCode: string | null
  errorMessage: string | null
}

export type TerminalCloseReason =
  "exited" | "closed" | "disconnected" | "idle" | "signed_out" | "connection_lost"
