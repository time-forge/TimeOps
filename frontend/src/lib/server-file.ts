import type { ServerFile } from "@/@types/models"
import type { SortState } from "@/components/shared/data-list"

export const ROOT_PATH = "/"

export const joinPath = (directory: string, name: string) =>
  directory === ROOT_PATH ? ROOT_PATH + name : `${directory}/${name}`

/** "/opt/app" → [{ name: "opt", path: "/opt" }, { name: "app", path: "/opt/app" }]. */
export const pathParts = (path: string) =>
  path
    .split("/")
    .filter(Boolean)
    .map((name, index, all) => ({ name, path: `/${all.slice(0, index + 1).join("/")}` }))

export const parentPath = (path: string) => pathParts(path).at(-2)?.path ?? ROOT_PATH

/** Linux's limit is in bytes; the Api checks the same rules. */
const NAME_MAX_BYTES = 255

/** Why a name cannot be used, or null. */
export function fileNameProblem(name: string): string | null {
  if (!name) return "Enter a name."
  if (name.includes("/")) return "A name cannot contain '/'."
  if (name === "." || name === "..") return "'.' and '..' are not names."
  if (new TextEncoder().encode(name).length > NAME_MAX_BYTES) return "The name is too long."
  return null
}

export type FileSortField = "name" | "size" | "modifiedAt"

/** Folders always come first; the Api's own order (by name) is the default. */
export function sortFiles(files: ServerFile[], { sortBy, sortDesc }: SortState<FileSortField>) {
  if (!sortBy) return files
  const direction = sortDesc ? -1 : 1
  const compare = (a: ServerFile, b: ServerFile) =>
    sortBy === "size"
      ? a.size - b.size
      : a[sortBy].localeCompare(b[sortBy], undefined, { sensitivity: "base" })
  return [...files].sort(
    (a, b) =>
      Number(b.kind === "directory") - Number(a.kind === "directory") || direction * compare(a, b)
  )
}
