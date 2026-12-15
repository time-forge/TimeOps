import { useCallback, useEffect, useRef, useState } from "react"
import { isCancel } from "axios"

import { useInvalidateServerFiles } from "@/hooks/api/use-server-file"
import { getErrorMessage } from "@/lib/api-response"
import { serverFileService } from "@/services/api/server-file-service"

export type FileUpload = {
  id: string
  name: string
  directory: string
  size: number
  sent: number
  status: "waiting" | "uploading" | "done" | "failed" | "cancelled"
  error?: string
}

type Job = { id: string; file: File; directory: string; overwrite: boolean }

export const isActiveUpload = (upload: FileUpload) =>
  upload.status === "waiting" || upload.status === "uploading"

/**
 * Uploads to one server, one file after the other (each is an SSH connection on the server). They belong to the page:
 * leaving it, or choosing another server, cancels what is left.
 */
export function useFileUploads(workspaceId: string | undefined, serverId: string) {
  const [uploads, setUploads] = useState<FileUpload[]>([])
  // Not crypto.randomUUID: browsers only have it on HTTPS and localhost.
  const nextId = useRef(1)
  const queue = useRef<Job[]>([])
  const running = useRef<{ id: string; abort: AbortController } | null>(null)
  const invalidate = useInvalidateServerFiles(workspaceId, serverId)

  useEffect(
    () => () => {
      queue.current = []
      running.current?.abort.abort()
    },
    []
  )

  const update = (id: string, change: Partial<FileUpload>) =>
    setUploads((all) => all.map((u) => (u.id === id ? { ...u, ...change } : u)))

  const run = async () => {
    if (running.current) return
    for (let job = queue.current.shift(); job; job = queue.current.shift()) {
      const { id, file, directory, overwrite } = job
      const abort = new AbortController()
      running.current = { id, abort }
      update(id, { status: "uploading" })
      try {
        await serverFileService.upload(
          workspaceId!,
          serverId,
          file,
          { directory, name: file.name, overwrite },
          { signal: abort.signal, onProgress: (sent) => update(id, { sent }) }
        )
        update(id, { status: "done", sent: file.size })
        void invalidate()
      } catch (error) {
        update(
          id,
          isCancel(error)
            ? { status: "cancelled" }
            : { status: "failed", error: getErrorMessage(error) }
        )
      }
    }
    running.current = null
  }

  /** Files over `maxBytes` are refused here: the Api would only say so after the browser started sending. */
  const add = (files: File[], directory: string, overwrite: boolean, maxBytes: number) => {
    const jobs = files.map((file) => ({ id: String(nextId.current++), file, directory, overwrite }))
    const fits = (job: Job) => job.file.size <= maxBytes
    setUploads((all) => [
      ...all,
      ...jobs.map((job): FileUpload => {
        const base = { id: job.id, name: job.file.name, directory, size: job.file.size, sent: 0 }
        return fits(job)
          ? { ...base, status: "waiting" }
          : { ...base, status: "failed", error: "Larger than the upload limit." }
      }),
    ])
    queue.current.push(...jobs.filter(fits))
    void run()
  }

  const cancel = (id: string) => {
    if (running.current?.id === id) {
      running.current.abort.abort()
      return
    }
    queue.current = queue.current.filter((job) => job.id !== id)
    update(id, { status: "cancelled" })
  }

  const clearFinished = useCallback(() => setUploads((all) => all.filter(isActiveUpload)), [])

  return { uploads, add, cancel, clearFinished }
}
