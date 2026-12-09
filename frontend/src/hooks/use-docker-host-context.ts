import { useParams } from "@tanstack/react-router"

/** The Docker host id when the current route is inside /docker-hosts/$hostId, otherwise undefined. */
export function useDockerHostContext(): string | undefined {
  return useParams({ strict: false }).hostId
}
