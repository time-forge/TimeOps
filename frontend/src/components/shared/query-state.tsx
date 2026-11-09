import { getErrorMessage } from "@/lib/api-response"
import { Skeleton } from "@/components/ui/skeleton"

/** Loading and error placeholders shared by pages that wait on a query. */
export function QueryState({
  isLoading,
  error,
  rows = 4,
}: {
  isLoading: boolean
  error: unknown
  rows?: number
}) {
  if (error) {
    return (
      <div className="rounded-lg border border-destructive/30 bg-destructive/10 p-4 text-sm text-destructive">
        {getErrorMessage(error)}
      </div>
    )
  }
  if (isLoading) {
    return (
      <div className="space-y-2">
        {Array.from({ length: rows }, (_, i) => (
          <Skeleton key={i} className="h-10 w-full" />
        ))}
      </div>
    )
  }
  return null
}

export function EmptyState({ title, description }: { title: string; description?: string }) {
  return (
    <div className="flex flex-col items-center justify-center rounded-lg border border-dashed px-6 py-16 text-center">
      <p className="text-sm font-medium">{title}</p>
      {description && <p className="mt-1 max-w-md text-xs text-muted-foreground">{description}</p>}
    </div>
  )
}
