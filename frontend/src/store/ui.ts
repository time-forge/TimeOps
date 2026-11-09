import { create } from "zustand"

export type DockTab = "logs" | "terminal"

type UiState = {
  commandOpen: boolean
  setCommandOpen: (open: boolean) => void
  dockOpen: boolean
  dockTab: DockTab
  openDock: (tab: DockTab) => void
  closeDock: () => void
}

export const useUiStore = create<UiState>((set) => ({
  commandOpen: false,
  setCommandOpen: (commandOpen) => set({ commandOpen }),
  dockOpen: false,
  dockTab: "logs",
  openDock: (dockTab) => set({ dockOpen: true, dockTab }),
  closeDock: () => set({ dockOpen: false }),
}))
