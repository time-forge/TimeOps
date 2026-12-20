/**
 * Folding sidebar sections (`collapsible` in config/navigation.ts) the user opened: a display choice of this browser,
 * shared by every workspace. Holds section labels only, never data.
 */
export const NAV_SECTIONS_STORAGE_KEY = "timeops.nav.open-sections"

export function readOpenSections(): string[] {
  try {
    const stored: unknown = JSON.parse(localStorage.getItem(NAV_SECTIONS_STORAGE_KEY) ?? "[]")
    return Array.isArray(stored) && stored.every((v) => typeof v === "string") ? stored : []
  } catch {
    return []
  }
}

export function saveSectionOpen(label: string, open: boolean) {
  const others = readOpenSections().filter((l) => l !== label)
  try {
    localStorage.setItem(
      NAV_SECTIONS_STORAGE_KEY,
      JSON.stringify(open ? [...others, label] : others)
    )
  } catch {
    // Storage blocked (private mode): the section still opens, it is just not remembered.
  }
}
