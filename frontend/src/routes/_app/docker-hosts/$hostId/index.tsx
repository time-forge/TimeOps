import { createFileRoute, redirect } from "@tanstack/react-router"

/** A Docker host opens on its containers. */
export const Route = createFileRoute("/_app/docker-hosts/$hostId/")({
  beforeLoad: ({ params }) => {
    throw redirect({ to: "/docker-hosts/$hostId/containers", params })
  },
})
