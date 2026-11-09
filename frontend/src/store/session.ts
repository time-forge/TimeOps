import { create } from "zustand"

// Local (desktop) mode: the desktop shell passes a per-launch token; the Api rejects requests without it.
// Server mode (later) uses cookie auth instead and leaves the token empty.
type SessionState = {
  apiToken: string | null
  setApiToken: (token: string | null) => void
}

export const useSessionStore = create<SessionState>((set) => ({
  apiToken: null,
  setApiToken: (apiToken) => set({ apiToken }),
}))
