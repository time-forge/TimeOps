# Server files (SFTP) — design

## Intent

Browse a server's files and move files to and from it in the web UI, without a terminal or a separate SFTP program.

## Decided with the user

- A page of its own in the sidebar (`/files`), not a tab of the server. Without a server chosen it asks for one to
  connect to.
- The URL holds only the server's id (`/files/$serverId`); a reload starts at the home folder.
- A session is kept while the page is used (option B below).
- **No sudo in this version.** The rights are those of the SSH user.

## Scope

List, upload (several files, drag and drop), download, new folder, rename, delete (folders with their content).
Not now: sudo, editing a file in the browser, folder upload / download, moving between folders, chmod / chown, transfers
that survive leaving the page.

## Approaches

- **Where the engine lives:** in `TimeOps.Provisioning/Ssh`, not a `TimeOps.Sftp` project: engines do not reference each
  other, so a project of its own would copy the login and the host key check. When another engine needs SSH directly, the
  whole folder moves to a `TimeOps.Ssh`. `SshNetConnection` holds what the shell and SFTP connectors share.
- **A connection per request** (simple, every click waits for a handshake) or **B: one session per user and server, closed
  when idle** (chosen). The session is a speed-up only: a lost one is opened again. Transfers have their own connections.

## Choices of the builder

- `SftpClient.Delete*` / `RenameFile` resolve links first, so deleting a link deletes its target. Entries are taken from
  their folder's listing and act on themselves.
- Uploads: temporary file + rename, see `docs/api/server-files.md`.
- The session key holds `servers.connection_version` and the credential's `updated_at`: an edited server or a changed
  password or key never reuses an old connection.
- `/` and the home folder cannot be deleted; a folder needs its name typed.
- sudo later: SFTP cannot raise its rights, so it needs fixed scripts run with `sudo -n` next to the SFTP path.

## Tests

`RealSftpTests` (`TIMEOPS_SFTP_E2E=1`, OpenSSH in Docker): links, rights, modes, owners, broken uploads.
`ServerFileTests` / `ServerFileSessionsTests`: service rules, isolation, audit, sessions.
