import { createFileRoute } from "@tanstack/react-router"

import { FileBrowser } from "@/components/files/file-browser"

// Only the server is in the URL: the folder is the page's own state, and a reload starts at the home folder.
export const Route = createFileRoute("/_app/files/$serverId")({
  component: ServerFilesPage,
})

function ServerFilesPage() {
  const { serverId } = Route.useParams()
  // A new server is a new visit: folder, filter and uploads start over.
  return <FileBrowser key={serverId} serverId={serverId} />
}
