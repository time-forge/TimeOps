import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { MutationCache, QueryClient, QueryClientProvider } from "@tanstack/react-query"
import { RouterProvider } from "@tanstack/react-router"
import { Toaster, toast } from "sonner"

import { TooltipProvider } from "@/components/ui/tooltip"

import { getErrorMessage } from "@/lib/api-response"
import { createAppRouter } from "@/router"
import "@/index.css"

const queryClient = new QueryClient({
  mutationCache: new MutationCache({
    onError: (error, _variables, _context, mutation) => {
      const meta = mutation.options.meta as { skipErrorToast?: boolean } | undefined
      if (!meta?.skipErrorToast) toast.error(getErrorMessage(error))
    },
  }),
  defaultOptions: {
    queries: { retry: 1, staleTime: 30_000 },
  },
})

const router = createAppRouter(queryClient)

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <TooltipProvider>
        <RouterProvider router={router} />
      </TooltipProvider>
      <Toaster position="top-right" richColors theme="dark" />
    </QueryClientProvider>
  </StrictMode>
)
