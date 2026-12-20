import type { QueryClient } from "@tanstack/react-query"
import { createRouter } from "@tanstack/react-router"

import { WORKSPACE_BASEPATH } from "@/lib/workspace-url"
import { routeTree } from "@/routeTree.gen"

export type RouterContext = {
  queryClient: QueryClient
}

export function createAppRouter(queryClient: QueryClient) {
  return createRouter({
    routeTree,
    context: { queryClient },
    // The workspace prefix of the address (`/w/{slug}`): links and pages never see it.
    basepath: WORKSPACE_BASEPATH,
    defaultPreload: "intent",
  })
}

declare module "@tanstack/react-router" {
  interface Register {
    router: ReturnType<typeof createAppRouter>
  }
}
