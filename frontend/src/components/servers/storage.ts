import type { Filesystem, ServerMetrics } from "@/@types/models"

/**
 * The filesystem closest to full: what "Disk" means in the list (filling `/var` breaks k3s just like filling `/`).
 * Falls back to the "/" totals for samples without the per-filesystem list.
 */
export function fullestFilesystem(metrics: ServerMetrics): Filesystem {
  const usage = (fs: Filesystem) => (fs.totalBytes > 0 ? fs.usedBytes / fs.totalBytes : 0)
  const fullest = [...metrics.filesystems].sort((a, b) => usage(b) - usage(a))[0]
  return (
    fullest ?? {
      mountPoint: "/",
      device: "",
      fsType: "",
      totalBytes: metrics.diskTotalBytes,
      usedBytes: metrics.diskUsedBytes,
    }
  )
}
