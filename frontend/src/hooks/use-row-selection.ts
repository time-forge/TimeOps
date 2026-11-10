import { useState } from "react"

/**
 * Checkbox selection over the rows on screen. A row that leaves the screen (filter, search, page change, deleted)
 * is dropped from the selection, so a bulk action never touches a row the user cannot see.
 */
export function useRowSelection(visibleIds: readonly string[]) {
  const [selected, setSelected] = useState<ReadonlySet<string>>(() => new Set())
  // Adjusting state while rendering (React's pattern for "reset when a prop changes"): no extra render with stale rows.
  const visibleKey = visibleIds.join(",")
  const [prevKey, setPrevKey] = useState(visibleKey)
  if (visibleKey !== prevKey) {
    setPrevKey(visibleKey)
    setSelected((prev) => new Set(visibleIds.filter((id) => prev.has(id))))
  }

  const selectedIds = visibleIds.filter((id) => selected.has(id))
  const allSelected = visibleIds.length > 0 && selectedIds.length === visibleIds.length

  return {
    selectedIds,
    allSelected,
    someSelected: selectedIds.length > 0 && !allSelected,
    isSelected: (id: string) => selected.has(id),
    toggle: (id: string, checked: boolean) =>
      setSelected((prev) => {
        const next = new Set(prev)
        if (checked) next.add(id)
        else next.delete(id)
        return next
      }),
    toggleAll: (checked: boolean) => setSelected(new Set(checked ? visibleIds : [])),
    clear: () => setSelected(new Set()),
  }
}
