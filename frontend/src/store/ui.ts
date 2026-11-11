import { create } from "zustand"

type UiState = {
  commandOpen: boolean
  setCommandOpen: (open: boolean) => void
  /** Cluster resource pages refetch every few seconds while true (the Live toggle). */
  livePolling: boolean
  setLivePolling: (live: boolean) => void
}

export const useUiStore = create<UiState>((set) => ({
  commandOpen: false,
  setCommandOpen: (commandOpen) => set({ commandOpen }),
  livePolling: true,
  setLivePolling: (livePolling) => set({ livePolling }),
}))
