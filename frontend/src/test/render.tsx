import { QueryClient, QueryClientProvider } from "@tanstack/react-query"
import {
  createMemoryHistory,
  createRootRoute,
  createRootRouteWithContext,
  createRouter,
  type AnyRoute,
  RouterProvider,
} from "@tanstack/react-router"
import { render, renderHook } from "@testing-library/react"
import { AxiosError, type AxiosResponse } from "axios"

import type { ApiErrorResponse } from "@/@types/common"

/** A client of its own for each test, so no test sees the cache of another. */
const newQueryClient = () => new QueryClient({ defaultOptions: { queries: { retry: false } } })

function withQueryClient() {
  const queryClient = newQueryClient()
  const wrapper = ({ children }: { children: React.ReactNode }) => (
    <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
  )
  return { queryClient, wrapper }
}

export function renderWithQuery(ui: React.ReactNode) {
  const { queryClient, wrapper } = withQueryClient()
  return { queryClient, ...render(ui, { wrapper }) }
}

export function renderHookWithQuery<T>(hook: () => T) {
  const { queryClient, wrapper } = withQueryClient()
  return { queryClient, ...renderHook(hook, { wrapper }) }
}

/**
 * One file route alone at `path` (it may have a query string), without the layouts around it and their guards. `cached`
 * fills the query cache first: query objects (`setupStatusQuery`) keep their own reference to the service method, so a spy
 * does not reach them.
 */
export function renderRoute(
  route: AnyRoute,
  path: string,
  cached: [queryKey: string[], data: unknown][] = []
) {
  const { queryClient, wrapper } = withQueryClient()
  for (const [queryKey, data] of cached) queryClient.setQueryData(queryKey, data)
  const root = createRootRouteWithContext<{ queryClient: QueryClient }>()()
  const pathname = path.split("?")[0]
  const page = route.update({ id: pathname, path: pathname, getParentRoute: () => root } as never)
  const router = createRouter({
    routeTree: root.addChildren([page]),
    history: createMemoryHistory({ initialEntries: [path] }),
    context: { queryClient },
  })
  return {
    queryClient,
    router,
    ...render(<RouterProvider router={router as never} />, { wrapper }),
  }
}

/** A component with links in it. */
export function renderWithRouter(ui: React.ReactNode) {
  const { queryClient, wrapper } = withQueryClient()
  const router = createRouter({
    routeTree: createRootRoute({ component: () => ui }),
    history: createMemoryHistory(),
  })
  return { queryClient, ...render(<RouterProvider router={router as never} />, { wrapper }) }
}

/** The error a service rejects with when the Api answers `code`. */
export function apiError(status: number, code: string, message = code) {
  const data: ApiErrorResponse = { success: false, traceId: "test", error: { code, message } }
  return new AxiosError(message, undefined, undefined, undefined, {
    status,
    data,
  } as AxiosResponse<ApiErrorResponse>)
}
