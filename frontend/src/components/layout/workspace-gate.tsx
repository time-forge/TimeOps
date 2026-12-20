import { Button } from "@/components/ui/button"
import { useWorkspaceMissing } from "@/hooks/use-workspace-id"
import { WORKSPACE_SLUG } from "@/lib/workspace-url"

/**
 * The page, unless the address names a workspace the user does not have (`/w/{slug}`): then "not found", never the page
 * in another workspace. "Not yours" and "does not exist" look the same, as in the Api.
 */
export function WorkspaceGate({
  slug = WORKSPACE_SLUG,
  children,
}: {
  slug?: string
  children: React.ReactNode
}) {
  if (!useWorkspaceMissing(slug)) return children
  return (
    <div className="flex flex-col items-center justify-center px-6 py-24 text-center">
      <h1 className="text-page-title">Workspace not found</h1>
      <p className="mt-2 max-w-md text-sm text-muted-foreground">
        The workspace “{slug}” does not exist, or you are not a member of it.
      </p>
      {/* A plain link: the router would keep the workspace prefix. */}
      <Button className="mt-6" variant="outline" render={<a href="/" />}>
        Go to the default workspace
      </Button>
    </div>
  )
}
