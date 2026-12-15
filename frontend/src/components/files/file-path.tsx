import { Fragment } from "react"

import { Button } from "@/components/ui/button"
import { IconButton } from "@/components/shared/icon-button"
import { ROOT_PATH, parentPath, pathParts } from "@/lib/server-file"

/** Where the page is: every folder of the path is a button. */
export function FilePath({
  path,
  homePath,
  onHome,
  onOpen,
}: {
  path: string
  /** Unknown until a folder was listed; "Home folder" works without it. */
  homePath?: string
  onHome: () => void
  onOpen: (path: string) => void
}) {
  const parts = pathParts(path)
  return (
    <nav aria-label="Folder" className="flex min-w-0 flex-wrap items-center gap-0.5">
      <IconButton icon="home" label="Home folder" disabled={path === homePath} onClick={onHome} />
      <IconButton
        icon="moveUp"
        label="Parent folder"
        disabled={path === ROOT_PATH}
        onClick={() => onOpen(parentPath(path))}
      />
      <Button
        variant="ghost"
        size="sm"
        className="px-2 font-mono"
        aria-label="Root folder"
        disabled={parts.length === 0}
        onClick={() => onOpen(ROOT_PATH)}
      >
        /
      </Button>
      {parts.map((part, index) => {
        const current = index === parts.length - 1
        return (
          <Fragment key={part.path}>
            {index > 0 && (
              <span aria-hidden className="text-muted-foreground">
                /
              </span>
            )}
            <Button
              variant="ghost"
              size="sm"
              className="max-w-60 px-1.5 font-mono"
              aria-current={current ? "page" : undefined}
              onClick={() => onOpen(part.path)}
            >
              <span className="truncate">{part.name}</span>
            </Button>
          </Fragment>
        )
      })}
    </nav>
  )
}
