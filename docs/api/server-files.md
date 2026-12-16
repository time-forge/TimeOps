# Server files API

The files of a server over SFTP (the Files page). All routes are workspace-scoped, need a session (`docs/api/auth.md`)
and start with `/api/v1/workspaces/{ws}/servers/{id}/files`. Design:
`docs/superpowers/specs/2026-12-15-server-files-design.md`.

TimeOps logs in with the server's stored user and credential and **requires the pinned host key**. Everything runs with
the rights of that user: there is no sudo. Every route needs the permission `files.use` (`docs/api/permissions.md`).

| Method | Route | Input → success | Errors (besides the common ones) |
|---|---|---|---|
| GET | `/?path=` | `ServerDirectoryResponse { path, homePath, entries, truncated, maxUploadBytes }`; no `path` = the login user's home. `path` in the answer is the real one (links resolved). Folders first, then by name | 400 `SERVER_FILE_NOT_A_DIRECTORY` |
| POST | `/directories` | `{ path }` → 204 | 409 `SERVER_FILE_EXISTS` |
| POST | `/rename` | `{ path, newName }` → 204; same folder, never replaces | 409 `SERVER_FILE_EXISTS`, 400 `SERVER_FILE_PROTECTED` (`/`) |
| POST | `/delete` | `{ path, recursive }` → 204 | 409 `SERVER_FILE_DIRECTORY_NOT_EMPTY` (without `recursive`), 400 `SERVER_FILE_PROTECTED` (`/`, the home folder) |
| GET | `/content/check?path=` | 204 when the file can be read. Call it before a browser download, which cannot show an error | 400 `SERVER_FILE_NOT_A_FILE` |
| GET | `/content?path=` | The bytes, `application/octet-stream`, always an attachment | 400 `SERVER_FILE_NOT_A_FILE`, 409 `SERVER_FILE_TRANSFER_LIMIT` |
| PUT | `/content?directory=&name=&overwrite=` | Body = the bytes → `{ replaced }` | 409 `SERVER_FILE_EXISTS` (without `overwrite`), 413 `SERVER_FILE_TOO_LARGE`, 409 `SERVER_FILE_TRANSFER_LIMIT` |

Common errors: 400 `VALIDATION_FAILED` (a path must be absolute, ≤ 4096 characters; a name has no `/`, ≤ 255 bytes), 403
`SERVER_FILE_PERMISSION_DENIED`, 404 `SERVER_NOT_FOUND` / `SERVER_FILE_NOT_FOUND`, 409 `SERVER_HOST_KEY_MISMATCH` /
`SERVER_FILE_SESSION_LIMIT`, 502 `SERVER_CONNECTION_FAILED` / `SERVER_FILE_SFTP_UNAVAILABLE` (no sftp subsystem in sshd) /
`SERVER_FILE_REFUSED` (the server gave no reason: disk full, read-only).

## Behaviour

- `entries[]`: `{ name, path, kind, size, modifiedAt, permissions, userId, groupId }`, `kind` = `file` \| `directory` \|
  `symlink` \| `other`. A link is described itself. Rename and delete act on the link, never on its target; a recursive
  delete does not follow links.
- An upload goes to `.timeops-upload-<id>` next to the target, then replaces it in one step: a broken upload leaves the old
  file. A replaced file keeps its mode and owner. When the SSH user may not recreate it with that owner, the complete
  upload is copied into the old file; if the connection to the server breaks during that copy, the complete upload stays
  as `.timeops-upload-<id>`. The user must be able to create files in the folder, else 403.
- Browsing reuses one SFTP session per user and server (a new one after the server or its credential changed); each upload and download has a connection of its own.
- A download stops at the size the file had when it was opened (a log may grow meanwhile).

## Settings (section `ServerFiles`)

`IdleTimeoutSeconds` 300, `IdleCheckSeconds` 30, `MaxSessions` 50, `MaxTransfers` 10, `MaxUploadMegabytes` 2048,
`MaxEntries` 5000 (entries per listing). A reverse proxy in front of TimeOps may have a lower upload limit of its own.

## Audit

Category `server`, target = the server. Details name paths, never content. Listing is not audited.

| Action | Details |
|---|---|
| `server.file.upload` | `path`, `size`, `replaced` |
| `server.file.download` | `path`, `size`; recorded before the content is sent |
| `server.file.rename` | `path`, `newName` |
| `server.file.delete` | `path`, `recursive`; outcome `failed` when a recursive delete stopped on the way |
| `server.directory.create` | `path` |
