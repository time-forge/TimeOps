import { create } from "zustand"

/** The pod whose shell panel is open; `containers` fills the panel's container picker. */
export type PodShellTarget = {
  clusterId: string
  namespace: string
  pod: string
  containers: string[]
}

type PodShellState = {
  target: PodShellTarget | null
  open: (target: PodShellTarget) => void
  close: () => void
}

/** One pod shell at a time (the fixed panel in the cluster layout); opening another pod replaces it. */
export const usePodShellStore = create<PodShellState>((set) => ({
  target: null,
  open: (target) => set({ target }),
  close: () => set({ target: null }),
}))
