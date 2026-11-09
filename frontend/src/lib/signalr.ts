import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr"

// One connection per hub path (e.g. "/hubs/runs"). Reconnects automatically; callers re-subscribe
// in `onreconnected` and reload persisted state over REST, so no event is lost while disconnected.
// Authenticated by the same-origin session cookie.
export function createHubConnection(path: string): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(path, { withCredentials: true })
    .withAutomaticReconnect()
    .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Warning)
    .build()
}
