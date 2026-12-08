import { Tabs, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { cn } from "@/lib/utils"

export type PageTab<T extends string> = { value: T; label: React.ReactNode }

/**
 * A page's tabs (docs/ui.md "Page tabs"): line tabs on the left, a full-width line under them, the active one
 * underlined in primary. The page keeps the value (usually `?tab=` in the URL) and renders the panel itself.
 */
export function PageTabs<T extends string>({
  value,
  onValueChange,
  tabs,
  className,
}: {
  value: T
  onValueChange: (value: T) => void
  tabs: readonly PageTab<T>[]
  className?: string
}) {
  return (
    <Tabs
      value={value}
      onValueChange={(next) => onValueChange(next as T)}
      className={cn("shrink-0", className)}
    >
      <TabsList variant="line" className="w-full justify-start gap-4 border-b">
        {tabs.map((tab) => (
          <TabsTrigger key={tab.value} value={tab.value} className="flex-none">
            {tab.label}
          </TabsTrigger>
        ))}
      </TabsList>
    </Tabs>
  )
}
