import type { LucideIcon } from "lucide-react"

/**
 * Full-page frame of /login and /setup: top bar, centred card with a soft glow, footer. Ported from the KubeLens
 * login mockup with the app's theme tokens instead of its hard-coded colours.
 */
export function AuthLayout({
  icon: Icon,
  title,
  description,
  children,
}: {
  icon: LucideIcon
  title: string
  description: string
  children: React.ReactNode
}) {
  return (
    <div className="flex min-h-svh w-full flex-col justify-between bg-background text-foreground selection:bg-primary selection:text-primary-foreground">
      <header className="flex h-14 items-center justify-between border-b px-6">
        <div className="flex items-center gap-2.5">
          <div className="flex size-8 items-center justify-center rounded-lg bg-primary text-base font-bold text-primary-foreground shadow-lg shadow-primary/30">
            T
          </div>
          <span className="text-lg font-bold tracking-tight">TimeOps</span>
        </div>
        <span className="inline-flex items-center gap-1.5 rounded-full border bg-card px-2.5 py-1 text-xs text-muted-foreground">
          <span className="size-2 animate-pulse rounded-full bg-success" />
          Infrastructure gateway
        </span>
      </header>

      <main className="flex flex-1 items-center justify-center p-4">
        <div className="relative w-full max-w-md overflow-hidden rounded-2xl border bg-card p-7 text-card-foreground shadow-2xl backdrop-blur-xl">
          <div className="pointer-events-none absolute -top-24 -left-24 size-48 rounded-full bg-primary/10 blur-3xl" />
          <div className="pointer-events-none absolute -right-24 -bottom-24 size-48 rounded-full bg-primary/10 blur-3xl" />

          <div className="relative mb-6 text-center">
            <div className="mx-auto mb-3 flex size-12 items-center justify-center rounded-xl border border-primary/30 bg-primary/15 text-primary">
              <Icon className="size-6" />
            </div>
            <h1 className="text-xl font-bold tracking-tight">{title}</h1>
            <p className="mt-1 text-xs text-muted-foreground">{description}</p>
          </div>

          <div className="relative">{children}</div>
        </div>
      </main>

      <footer className="flex h-12 items-center border-t px-6 text-[11px] text-muted-foreground">
        TimeOps · self-hosted
      </footer>
    </div>
  )
}

/** Red box above the form; shows the Api's error message. */
export function AuthError({ message }: { message: string | null }) {
  if (!message) return null
  return (
    <div
      role="alert"
      className="mb-4 rounded-lg border border-destructive/30 bg-destructive/10 p-3 text-xs text-destructive"
    >
      {message}
    </div>
  )
}
