import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr"

import { useSessionStore } from "@/store/session"

// One connection per hub path (e.g. "/hubs/runs"). Reconnects automatically; callers re-subscribe
// in `onreconnected` and reload persisted state over REST, so no event is lost while disconnected.
export function createHubConnection(path: string): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(path, {
      accessTokenFactory: () => useSessionStore.getState().apiToken ?? "",
      withCredentials: true,
    })
    .withAutomaticReconnect()
    .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Warning)
    .build()
}
