import type { QueryClient } from "@tanstack/react-query"
import { redirect } from "@tanstack/react-router"

import { isSystemAdmin, meQuery } from "@/hooks/api/use-auth"

/** `beforeLoad` of the installation-wide pages. The Api refuses everyone else; this only avoids a page showing that error. */
export async function requireSystemAdmin({
  context: { queryClient },
}: {
  context: { queryClient: QueryClient }
}) {
  if (!isSystemAdmin(await queryClient.ensureQueryData(meQuery))) throw redirect({ to: "/" })
}
