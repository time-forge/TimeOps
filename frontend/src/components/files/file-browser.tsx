import { useRef, useState } from "react"
import { Link, useNavigate } from "@tanstack/react-router"
import { File, FileQuestion, FileSymlink, Folder, Search } from "lucide-react"
import { toast } from "sonner"

import type { ServerFile, ServerFileKind } from "@/@types/models"
import { FileNameDialog } from "@/components/files/file-name-dialog"
import { FilePath } from "@/components/files/file-path"
import { UploadList } from "@/components/files/upload-list"
import { ConfirmDialog } from "@/components/shared/confirm-dialog"
import {
  DataListCard,
  ListPage,
  SortableHead,
  TablePagination,
  type SortState,
} from "@/components/shared/data-list"
import { ErrorBanner } from "@/components/shared/error-banner"
import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { LoadingSkeleton } from "@/components/shared/loading-skeleton"
import { PageHeader } from "@/components/shared/page-header"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { InputGroup, InputGroupAddon, InputGroupInput } from "@/components/ui/input-group"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table"
import { useGetServerById, useGetServerList } from "@/hooks/api/use-server"
import {
  useCreateServerDirectory,
  useDeleteServerFile,
  useDownloadServerFile,
  useGetServerFiles,
  useRenameServerFile,
} from "@/hooks/api/use-server-file"
import { useFileUploads } from "@/hooks/use-file-uploads"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { DEFAULT_PAGE_SIZE, STICKY_HEADER } from "@/lib/data-list"
import { formatAgo, formatBytes } from "@/lib/format"
import { ROOT_PATH, joinPath, sortFiles, type FileSortField } from "@/lib/server-file"
import { cn } from "@/lib/utils"

const HOST_KEY_MISMATCH = "SERVER_HOST_KEY_MISMATCH"
const COLUMNS = 5
const SERVER_PAGE = 100
/** Names listed in the replace dialog; the rest are counted. */
const LISTED_NAMES = 5

const KIND_ICONS: Record<ServerFileKind, typeof File> = {
  directory: Folder,
  file: File,
  symlink: FileSymlink,
  other: FileQuestion,
}

/**
 * The files of one server over SFTP, with the rights of its SSH user. The Api returns a whole folder (capped,
 * `truncated`); filter, sort and pages work on it here. The folder is not in the URL.
 */
export function FileBrowser({ serverId }: { serverId: string }) {
  const workspaceId = useWorkspaceId()
  const navigate = useNavigate()
  const { data: server } = useGetServerById(workspaceId, serverId)
  const { data: serverPage } = useGetServerList(workspaceId, { pageSize: SERVER_PAGE })

  /** What was asked for; undefined = the home folder. */
  const [path, setPath] = useState<string>()
  const [filter, setFilter] = useState("")
  const [sort, setSort] = useState<SortState<FileSortField>>({})
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE)
  const listing = useGetServerFiles(workspaceId, serverId, path)
  // A failed refresh keeps the old data in the query: the error wins.
  const directory = listing.error ? undefined : listing.data
  const currentPath = directory?.path ?? path ?? ROOT_PATH

  const uploads = useFileUploads(workspaceId, serverId)
  const createDirectory = useCreateServerDirectory(workspaceId, serverId, {
    meta: { skipErrorToast: true },
  })
  const rename = useRenameServerFile(workspaceId, serverId, { meta: { skipErrorToast: true } })
  const remove = useDeleteServerFile(workspaceId, serverId)
  const download = useDownloadServerFile(workspaceId, serverId)

  const [isCreating, setIsCreating] = useState(false)
  const [toRename, setToRename] = useState<ServerFile | null>(null)
  const [toDelete, setToDelete] = useState<ServerFile | null>(null)
  const [toReplace, setToReplace] = useState<{ files: File[]; names: string[] } | null>(null)
  const [isDragging, setIsDragging] = useState(false)
  const fileInput = useRef<HTMLInputElement>(null)

  const open = (next?: string) => {
    setPath(next)
    setFilter("")
    setPage(1)
  }

  const wanted = filter.trim().toLowerCase()
  const matching = sortFiles(
    (directory?.entries ?? []).filter((file) => file.name.toLowerCase().includes(wanted)),
    sort
  )
  const pages = Math.max(1, Math.ceil(matching.length / pageSize))
  const shownPage = Math.min(page, pages)
  const visible = matching.slice((shownPage - 1) * pageSize, shownPage * pageSize)

  const startUploads = (files: File[], overwrite: boolean) => {
    if (directory) uploads.add(files, directory.path, overwrite, directory.maxUploadBytes)
  }

  const chooseUploads = (files: File[]) => {
    if (!directory || files.length === 0) return
    const taken = new Set(directory.entries.map((file) => file.name))
    const names = files.map((file) => file.name).filter((name) => taken.has(name))
    if (names.length > 0) setToReplace({ files, names })
    else startUploads(files, false)
  }

  const onDrop = (event: React.DragEvent) => {
    event.preventDefault()
    setIsDragging(false)
    const items = [...event.dataTransfer.items].filter((item) => item.kind === "file")
    const files = items
      .filter((item) => !item.webkitGetAsEntry()?.isDirectory)
      .map((item) => item.getAsFile())
      .filter((file) => file !== null)
    if (files.length < items.length) toast.error("Folders cannot be uploaded, only files.")
    chooseUploads(files)
  }

  const closeCreate = () => {
    setIsCreating(false)
    createDirectory.reset()
  }
  const closeRename = () => {
    setToRename(null)
    rename.reset()
  }

  const servers = serverPage?.items ?? []
  const serverItems = servers.map((s) => ({ value: s.id, label: s.name }))
  // Beyond the first page of servers, the current one still shows its name.
  if (server && !serverItems.some((item) => item.value === serverId))
    serverItems.unshift({ value: server.id, label: server.name })

  return (
    <ListPage>
      <PageHeader
        divider={false}
        title="Files"
        meta={
          <Select
            items={serverItems}
            value={serverId}
            onValueChange={(next) =>
              next && void navigate({ to: "/files/$serverId", params: { serverId: next } })
            }
          >
            <SelectTrigger className="w-52" aria-label="Server">
              <SelectValue placeholder="Server" />
            </SelectTrigger>
            <SelectContent>
              {serverItems.map((item) => (
                <SelectItem key={item.value} value={item.value}>
                  {item.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        }
        description={
          server && (
            <>
              Connected as{" "}
              <span className="font-mono">
                {server.username}@{server.host}:{server.port}
              </span>
              , with the rights of that user.
            </>
          )
        }
        actions={
          <>
            <Button variant="outline" disabled={!directory} onClick={() => setIsCreating(true)}>
              <Icon name="newFolder" data-icon="inline-start" />
              New folder
            </Button>
            <Button disabled={!directory} onClick={() => fileInput.current?.click()}>
              <Icon name="upload" data-icon="inline-start" />
              Upload
            </Button>
            <input
              ref={fileInput}
              type="file"
              multiple
              hidden
              onChange={(event) => {
                chooseUploads([...(event.target.files ?? [])])
                event.target.value = "" // the same file can be chosen again
              }}
            />
          </>
        }
      />

      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2.5">
        <FilePath
          path={currentPath}
          homePath={directory?.homePath}
          onHome={() => open()}
          onOpen={open}
        />
        <div className="flex items-center gap-2">
          <InputGroup className="w-full sm:w-64">
            <InputGroupAddon>
              <Search />
            </InputGroupAddon>
            <InputGroupInput
              aria-label="Filter this folder"
              placeholder="Filter this folder..."
              value={filter}
              onChange={(event) => {
                setFilter(event.target.value)
                setPage(1)
              }}
            />
          </InputGroup>
          <IconButton
            icon="refresh"
            label="Refresh"
            variant="outline"
            size="md"
            spin={listing.isFetching}
            onClick={() => void listing.refetch()}
          />
        </div>
      </div>

      <UploadList
        uploads={uploads.uploads}
        onCancel={uploads.cancel}
        onClear={uploads.clearFinished}
      />

      {directory?.truncated && (
        <ErrorBanner
          tone="warning"
          className="shrink-0"
          message={`This folder is very large: only ${directory.entries.length} of its entries are listed.`}
        />
      )}

      {listing.error ? (
        <ErrorBanner
          className="shrink-0"
          title="This folder could not be opened"
          code={getErrorCode(listing.error)}
          message={getErrorMessage(listing.error)}
          action={
            getErrorCode(listing.error) === HOST_KEY_MISMATCH ? (
              <Button
                size="sm"
                variant="secondary"
                render={<Link to="/servers/$serverId" params={{ serverId }} />}
              >
                Review server
              </Button>
            ) : (
              <Button size="sm" variant="secondary" onClick={() => void listing.refetch()}>
                Try again
              </Button>
            )
          }
        />
      ) : (
        <div
          className={cn(
            "flex flex-col md:min-h-0 md:flex-1",
            isDragging && "outline-2 -outline-offset-2 outline-primary outline-dashed"
          )}
          onDragOver={(event) => {
            if (!directory || !event.dataTransfer.types.includes("Files")) return
            event.preventDefault()
            setIsDragging(true)
          }}
          onDragLeave={(event) => {
            if (!event.currentTarget.contains(event.relatedTarget as Node | null))
              setIsDragging(false)
          }}
          onDrop={onDrop}
        >
          <DataListCard
            footer={
              matching.length > 0 && (
                <TablePagination
                  page={shownPage}
                  pageSize={pageSize}
                  total={matching.length}
                  noun="entries"
                  onPageChange={setPage}
                  onPageSizeChange={(size) => {
                    setPageSize(size)
                    setPage(1)
                  }}
                />
              )
            }
          >
            <Table containerClassName="md:h-full md:overflow-auto">
              <TableHeader className={STICKY_HEADER}>
                <TableRow>
                  <SortableHead field="name" sort={sort} onSort={setSort} className="px-4">
                    Name
                  </SortableHead>
                  <SortableHead field="size" sort={sort} onSort={setSort} className="px-4">
                    Size
                  </SortableHead>
                  <SortableHead field="modifiedAt" sort={sort} onSort={setSort} className="px-4">
                    Modified
                  </SortableHead>
                  <TableHead className="px-4">Permissions</TableHead>
                  <TableHead className="px-4 text-right">Actions</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {!directory ? (
                  <LoadingSkeleton type="table" columns={COLUMNS} cellClassName="px-4" actions />
                ) : visible.length === 0 ? (
                  <TableRow className="hover:bg-transparent">
                    <TableCell
                      colSpan={COLUMNS}
                      className="py-12 text-center text-muted-foreground"
                    >
                      {wanted
                        ? "Nothing in this folder matches the filter."
                        : "This folder is empty. Drop files here to upload them."}
                    </TableCell>
                  </TableRow>
                ) : (
                  visible.map((file) => (
                    <FileRow
                      key={file.name}
                      file={file}
                      onOpen={() => open(file.path)}
                      onDownload={() => download.mutate(file.path)}
                      onRename={() => setToRename(file)}
                      onDelete={() => setToDelete(file)}
                    />
                  ))
                )}
              </TableBody>
            </Table>
          </DataListCard>
        </div>
      )}

      {isCreating && (
        <FileNameDialog
          title="New folder"
          description={
            <>
              In <span className="font-mono break-all">{currentPath}</span>
            </>
          }
          submitLabel="Create folder"
          isPending={createDirectory.isPending}
          error={createDirectory.error && getErrorMessage(createDirectory.error)}
          onClose={closeCreate}
          onSubmit={(name) =>
            createDirectory.mutate(
              { path: joinPath(currentPath, name) },
              {
                onSuccess: () => {
                  toast.success(`Folder ${name} created`)
                  closeCreate()
                },
              }
            )
          }
        />
      )}
      {toRename && (
        <FileNameDialog
          title={`Rename ${toRename.name}`}
          description="It stays in the same folder."
          initialName={toRename.name}
          submitLabel="Rename"
          isPending={rename.isPending}
          error={rename.error && getErrorMessage(rename.error)}
          onClose={closeRename}
          onSubmit={(newName) =>
            rename.mutate(
              { path: toRename.path, newName },
              {
                onSuccess: () => {
                  toast.success(`${toRename.name} renamed to ${newName}`)
                  closeRename()
                },
              }
            )
          }
        />
      )}
      <ConfirmDialog
        open={Boolean(toDelete)}
        onOpenChange={(next) => !next && setToDelete(null)}
        destructive
        title={toDelete?.kind === "directory" ? "Delete folder" : "Delete file"}
        subtitle="This action cannot be undone."
        description={
          <>
            {toDelete?.kind === "directory"
              ? "Deletes the folder and everything in it from the server: "
              : toDelete?.kind === "symlink"
                ? "Deletes the link from the server; what it points to stays: "
                : "Deletes the file from the server: "}
            <span className="font-mono break-all text-foreground">{toDelete?.path}</span>
          </>
        }
        confirmText={toDelete?.kind === "directory" ? toDelete.name : undefined}
        confirmLabel="Delete"
        pendingLabel="Deleting…"
        isPending={remove.isPending}
        onConfirm={() =>
          toDelete &&
          remove.mutate(
            { path: toDelete.path, recursive: toDelete.kind === "directory" },
            {
              onSuccess: () => toast.success(`${toDelete.name} deleted`),
              onSettled: () => setToDelete(null),
            }
          )
        }
      />
      <ConfirmDialog
        open={Boolean(toReplace)}
        onOpenChange={(next) => !next && setToReplace(null)}
        destructive
        title={toReplace?.names.length === 1 ? "Replace file" : "Replace files"}
        subtitle="The content on the server is lost."
        description={
          <>
            Already in this folder:{" "}
            <span className="font-mono break-all text-foreground">
              {toReplace?.names.slice(0, LISTED_NAMES).join(", ")}
              {toReplace &&
                toReplace.names.length > LISTED_NAMES &&
                ` and ${toReplace.names.length - LISTED_NAMES} more`}
            </span>
          </>
        }
        confirmLabel="Upload and replace"
        onConfirm={() => {
          if (toReplace) startUploads(toReplace.files, true)
          setToReplace(null)
        }}
      />
    </ListPage>
  )
}

function FileRow({
  file,
  onOpen,
  onDownload,
  onRename,
  onDelete,
}: {
  file: ServerFile
  onOpen: () => void
  onDownload: () => void
  onRename: () => void
  onDelete: () => void
}) {
  const KindIcon = KIND_ICONS[file.kind]
  // A link may point to a folder or a file: only the server knows, so both are offered.
  const opens = file.kind === "directory" || file.kind === "symlink"
  const downloads = file.kind === "file" || file.kind === "symlink"

  return (
    <TableRow>
      <TableCell className="max-w-96 px-4 py-2">
        <div className="flex min-w-0 items-center gap-2.5">
          <KindIcon
            className={cn("size-4 shrink-0", opens ? "text-primary" : "text-muted-foreground")}
          />
          {opens ? (
            <button
              type="button"
              className="truncate font-medium hover:text-primary hover:underline"
              title={file.name}
              onClick={onOpen}
            >
              {file.name}
            </button>
          ) : (
            <span className="truncate" title={file.name}>
              {file.name}
            </span>
          )}
        </div>
      </TableCell>
      <TableCell className="px-4 py-2 text-subtle-foreground tabular-nums">
        {file.kind === "file" ? formatBytes(file.size) : "—"}
      </TableCell>
      <TableCell
        className="px-4 py-2 text-subtle-foreground"
        title={new Date(file.modifiedAt).toLocaleString()}
      >
        {formatAgo(file.modifiedAt)}
      </TableCell>
      <TableCell
        className="px-4 py-2 font-mono text-xs text-muted-foreground"
        title={`User id ${file.userId}, group id ${file.groupId}`}
      >
        {file.permissions}
      </TableCell>
      <TableCell className="px-4 py-2 text-right">
        <DropdownMenu>
          <DropdownMenuTrigger
            render={
              <Button variant="ghost" size="icon-sm" aria-label={`Actions for ${file.name}`} />
            }
          >
            <Icon name="more" />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" className="w-36">
            {downloads && (
              <DropdownMenuItem onClick={onDownload}>
                <Icon name="download" />
                Download
              </DropdownMenuItem>
            )}
            <DropdownMenuItem onClick={onRename}>
              <Icon name="edit" />
              Rename
            </DropdownMenuItem>
            <DropdownMenuItem variant="destructive" onClick={onDelete}>
              <Icon name="delete" />
              Delete
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </TableCell>
    </TableRow>
  )
}
