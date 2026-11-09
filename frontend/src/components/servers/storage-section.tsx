import { HardDrive } from "lucide-react"

import type { Disk, ServerDetail } from "@/@types/models"
import { UsageTrack } from "@/components/servers/usage-bar"
import { Badge } from "@/components/ui/badge"
import { formatBytes, percent } from "@/lib/format"

const kindLabel: Record<string, string> = { ssd: "SSD", hdd: "HDD" }

/** Mounted filesystems (live, from the latest sample) and physical disks (facts, mounted or not). */
export function StorageSection({ server }: { server: ServerDetail }) {
  const filesystems = server.metrics?.filesystems ?? []
  const disks = server.facts?.disks ?? []

  return (
    <div className="space-y-4 rounded-xl border bg-card p-5">
      <div className="flex items-center gap-2 border-b pb-2">
        <HardDrive className="size-4 text-primary" />
        <h3 className="text-sm font-semibold">Storage</h3>
      </div>

      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <div className="space-y-2">
          <h4 className="text-xs font-semibold">Filesystems</h4>
          {filesystems.length === 0 ? (
            <p className="text-xs text-muted-foreground italic">
              Filesystem usage pending the next sample.
            </p>
          ) : (
            <ul className="space-y-2.5 text-xs">
              {filesystems.map((fs) => {
                const used = percent(fs.usedBytes, fs.totalBytes)
                return (
                  <li key={fs.mountPoint} className="space-y-1">
                    <div className="flex items-baseline justify-between gap-3">
                      <span className="truncate font-mono font-medium" title={fs.mountPoint}>
                        {fs.mountPoint}
                      </span>
                      <span className="shrink-0 font-mono text-[11px] text-muted-foreground">
                        {formatBytes(fs.usedBytes)} / {formatBytes(fs.totalBytes)} ({used}%)
                      </span>
                    </div>
                    <UsageTrack value={used} className="h-1.5" />
                    <p className="font-mono text-[10px] text-muted-foreground">
                      {fs.device} · {fs.fsType}
                    </p>
                  </li>
                )
              })}
            </ul>
          )}
        </div>

        <div className="space-y-2">
          <h4 className="text-xs font-semibold">Disks</h4>
          {disks.length === 0 ? (
            <p className="text-xs text-muted-foreground italic">
              No disk information (gathered on test and save).
            </p>
          ) : (
            <ul className="space-y-3 text-xs">
              {disks.map((disk) => (
                <DiskItem key={disk.name} disk={disk} />
              ))}
            </ul>
          )}
        </div>
      </div>
    </div>
  )
}

function MountLabel({
  mountPoint,
  fsType,
}: {
  mountPoint?: string | null
  fsType?: string | null
}) {
  return mountPoint ? (
    <span className="font-mono text-[11px]">
      {mountPoint}
      {fsType && <span className="text-muted-foreground"> ({fsType})</span>}
    </span>
  ) : (
    <Badge variant="outline" className="text-[10px] text-warning">
      not mounted
    </Badge>
  )
}

function DiskItem({ disk }: { disk: Disk }) {
  return (
    <li className="space-y-1.5 rounded-lg border bg-background p-3">
      <div className="flex items-center justify-between gap-3">
        <div className="flex min-w-0 items-center gap-2">
          <span className="font-mono font-semibold">{disk.name}</span>
          {kindLabel[disk.kind] && (
            <Badge variant="secondary" className="text-[10px]">
              {kindLabel[disk.kind]}
            </Badge>
          )}
          {disk.model && (
            <span className="truncate text-[11px] text-muted-foreground" title={disk.model}>
              {disk.model}
            </span>
          )}
        </div>
        <span className="shrink-0 font-mono font-medium">{formatBytes(disk.sizeBytes)}</span>
      </div>
      {disk.partitions.length === 0 ? (
        <div className="flex items-center justify-between gap-3 text-[11px] text-muted-foreground">
          <span>whole disk</span>
          <MountLabel mountPoint={disk.mountPoint} fsType={disk.fsType} />
        </div>
      ) : (
        <ul className="space-y-1">
          {disk.partitions.map((p) => (
            <li key={p.name} className="flex items-center justify-between gap-3 text-[11px]">
              <span className="font-mono text-muted-foreground">
                {p.name} · {formatBytes(p.sizeBytes)}
              </span>
              <MountLabel mountPoint={p.mountPoint} fsType={p.fsType} />
            </li>
          ))}
        </ul>
      )}
    </li>
  )
}
