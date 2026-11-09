import { createFileRoute } from "@tanstack/react-router"

export const Route = createFileRoute("/")({
  component: HomePage,
})

function HomePage() {
  return (
    <main className="flex min-h-svh flex-col items-center justify-center gap-2 p-6">
      <h1 className="text-2xl font-semibold">TimeOps</h1>
      <p className="text-sm text-muted-foreground">Self-hosted build, deploy and provisioning.</p>
    </main>
  )
}
