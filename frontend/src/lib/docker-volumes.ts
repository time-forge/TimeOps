/** A volume name as Docker accepts it; the backup command only ever takes such a name. */
const VOLUME_NAME = /^[a-zA-Z0-9][a-zA-Z0-9_.-]*$/

/** The archive the backup command writes: `<volume>-<yyyy-mm-dd>.tgz`. */
export function volumeBackupFile(name: string, date = new Date()): string {
  return `${name}-${date.toISOString().slice(0, 10)}.tgz`
}

/**
 * A tar.gz of every file of the volume in the current directory, made by a throwaway container (the volume mounted
 * read-only, run as root so it can read every file), then given to the login user (`$(id -u)` is expanded by the
 * server's shell before the container starts).
 */
export function volumeBackupCommand(name: string, date = new Date()): string {
  if (!VOLUME_NAME.test(name)) return ""
  const file = volumeBackupFile(name, date)
  return `docker run --rm -v ${name}:/data:ro -v "$PWD":/backup alpine sh -c "tar czf /backup/${file} -C /data . && chown $(id -u):$(id -g) /backup/${file}"`
}

/**
 * Replaces everything in the volume with the archive's files (the app uninstalled first): the volume's current files are
 * deleted, then the archive is unpacked into it, owners and permissions as they were backed up.
 */
export function volumeRestoreCommand(name: string, file: string): string {
  if (!VOLUME_NAME.test(name)) return ""
  return `docker run --rm -v ${name}:/data -v "$PWD":/backup alpine sh -c "find /data -mindepth 1 -delete && tar xzpf /backup/${file} -C /data"`
}

/** Copies the archive from the server to the current directory of the user's computer (run there, not on the server). */
export function volumeDownloadCommand(file: string): string {
  return `scp <user>@<server>:~/${file} .`
}
