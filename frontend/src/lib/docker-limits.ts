import type { DockerResourceLimits } from "@/@types/models"

/** Bounds of a template app's resource limits; the Api checks the same (`DockerApp` constants). */
export const MIN_MEMORY_MIB = 6
export const MAX_MEMORY_MIB = 1_048_576
export const MIN_CPU_MILLICORES = 10
export const MAX_CPU_MILLICORES = 256_000
export const MIB_PER_GIB = 1024
const MILLICORES_PER_CORE = 1000
export const UNLIMITED_SWAP = -1
export const MIN_CPU_SHARES = 2
export const MAX_CPU_SHARES = 262_144
export const DEFAULT_CPU_SHARES = 1024
export const CPUSET_MAX_LENGTH = 100
const CPUSET = /^\d{1,4}(-\d{1,4})?(,\d{1,4}(-\d{1,4})?)*$/

/** What a field accepts while typing (anything else is ignored): digits, and up to two decimals where allowed. */
export const MEMORY_INPUT: Record<"MB" | "GB", RegExp> = {
  MB: /^\d{0,7}$/,
  GB: /^\d{0,4}(\.\d{0,2})?$/,
}
export const CPU_INPUT = /^\d{0,3}(\.\d{0,2})?$/
export const WHOLE_MB_INPUT = /^\d{0,7}$/
export const SHARES_INPUT = /^\d{0,6}$/
export const CPUSET_INPUT = /^[\d,-]{0,100}$/

/** Swap: Docker's default (nothing written), none (0), an amount on top of the memory limit, or unlimited (-1). */
export type SwapMode = "default" | "none" | "amount" | "unlimited"
export const SWAP_MODES: { value: SwapMode; label: string }[] = [
  { value: "default", label: "Docker default" },
  { value: "none", label: "No swap" },
  { value: "amount", label: "Up to" },
  { value: "unlimited", label: "Unlimited" },
]

export type MemoryUnit = "MB" | "GB"
export const MEMORY_UNITS: MemoryUnit[] = ["MB", "GB"]

/** What the form edits: free text, so a half-typed value can be shown and checked. */
export type LimitsForm = {
  memory: string
  memoryUnit: MemoryUnit
  cpu: string
  /** Advanced: MB, whole numbers. */
  reservation: string
  swapMode: SwapMode
  swap: string
  shares: string
  cpuset: string
}

/**
 * The memory amount typed in one unit, written in the other (2 GB → 2048 MB, 1536 MB → 1.5 GB); kept as typed when
 * empty, not a number, or not exact in two decimals of GB.
 */
export function convertMemory(amount: string, from: MemoryUnit, to: MemoryUnit): string {
  const value = Number(amount)
  if (from === to || amount.trim() === "" || !Number.isFinite(value)) return amount
  const converted = to === "MB" ? value * MIB_PER_GIB : value / MIB_PER_GIB
  const rounded = Math.round(converted * 100) / 100
  return Math.abs(rounded - converted) < 1e-9 ? String(rounded) : amount
}

const text = (value: number | null | undefined) =>
  value === null || value === undefined ? "" : String(value)

function swapMode(swap: number | null | undefined): SwapMode {
  if (swap === null || swap === undefined) return "default"
  if (swap === UNLIMITED_SWAP) return "unlimited"
  return swap === 0 ? "none" : "amount"
}

/** The stored limits as form values: whole GiB shown as GB, anything else as MB. */
export function limitsForm(limits: DockerResourceLimits | null | undefined): LimitsForm {
  const mib = limits?.memoryLimitMib ?? null
  const millicores = limits?.cpuLimitMillicores ?? null
  const inGib = mib !== null && mib % MIB_PER_GIB === 0
  const swap = limits?.memorySwapMib
  return {
    memory: mib === null ? "" : String(inGib ? mib / MIB_PER_GIB : mib),
    memoryUnit: inGib ? "GB" : "MB",
    cpu: millicores === null ? "" : String(millicores / MILLICORES_PER_CORE),
    reservation: text(limits?.memoryReservationMib),
    swapMode: swapMode(swap),
    swap: swap !== null && swap !== undefined && swap > 0 ? String(swap) : "",
    shares: text(limits?.cpuShares),
    cpuset: limits?.cpuset ?? "",
  }
}

/** Whether any advanced field is set (the Advanced group opens then). */
export function hasAdvancedLimits(limits: DockerResourceLimits | null | undefined): boolean {
  return (
    (limits?.memoryReservationMib ?? null) !== null ||
    (limits?.memorySwapMib ?? null) !== null ||
    (limits?.cpuShares ?? null) !== null ||
    (limits?.cpuset ?? null) !== null
  )
}

/** The form as Api limits, or the problems by field (`memory`, `cpu`). Empty fields = no limit. */
export function parseLimits(
  form: LimitsForm
):
  | { limits: DockerResourceLimits; problems: null }
  | { limits: null; problems: Record<string, string> } {
  const problems: Record<string, string> = {}
  let memoryLimitMib: number | null = null
  let cpuLimitMillicores: number | null = null

  if (form.memory.trim() !== "") {
    const amount = Number(form.memory)
    const mib = form.memoryUnit === "GB" ? amount * MIB_PER_GIB : amount
    if (!Number.isInteger(mib) || mib < MIN_MEMORY_MIB || mib > MAX_MEMORY_MIB)
      problems.memory = `Between ${MIN_MEMORY_MIB} MB and ${MAX_MEMORY_MIB / MIB_PER_GIB} GB, a whole number of MB.`
    else memoryLimitMib = mib
  }
  if (form.cpu.trim() !== "") {
    const millicores = Math.round(Number(form.cpu) * MILLICORES_PER_CORE)
    const exact = Math.abs(Number(form.cpu) * MILLICORES_PER_CORE - millicores) < 1e-6
    if (
      !Number.isFinite(millicores) ||
      !exact ||
      millicores % MIN_CPU_MILLICORES !== 0 ||
      millicores < MIN_CPU_MILLICORES ||
      millicores > MAX_CPU_MILLICORES
    )
      problems.cpu = `Between ${MIN_CPU_MILLICORES / MILLICORES_PER_CORE} and ${MAX_CPU_MILLICORES / MILLICORES_PER_CORE} cores, at most two decimals.`
    else cpuLimitMillicores = millicores
  }

  let memoryReservationMib: number | null = null
  if (form.reservation.trim() !== "") {
    const mib = Number(form.reservation)
    if (!Number.isInteger(mib) || mib < MIN_MEMORY_MIB || mib > MAX_MEMORY_MIB)
      problems.reservation = `Between ${MIN_MEMORY_MIB} and ${MAX_MEMORY_MIB} MB.`
    else if (memoryLimitMib !== null && mib > memoryLimitMib)
      problems.reservation = "Not above the memory limit."
    else memoryReservationMib = mib
  }

  let memorySwapMib: number | null = null
  if (form.swapMode !== "default") {
    if (memoryLimitMib === null && !problems.memory)
      problems.swap = "Set a memory limit first: swap comes on top of it."
    else if (form.swapMode === "none") memorySwapMib = 0
    else if (form.swapMode === "unlimited") memorySwapMib = UNLIMITED_SWAP
    else {
      const mib = Number(form.swap)
      if (form.swap.trim() === "" || !Number.isInteger(mib) || mib < 1 || mib > MAX_MEMORY_MIB)
        problems.swap = `Between 1 and ${MAX_MEMORY_MIB} MB.`
      else memorySwapMib = mib
    }
  }

  let cpuShares: number | null = null
  if (form.shares.trim() !== "") {
    const shares = Number(form.shares)
    if (!Number.isInteger(shares) || shares < MIN_CPU_SHARES || shares > MAX_CPU_SHARES)
      problems.shares = `Between ${MIN_CPU_SHARES} and ${MAX_CPU_SHARES}.`
    else cpuShares = shares
  }

  let cpuset: string | null = null
  if (form.cpuset.trim() !== "") {
    const value = form.cpuset.trim()
    const ascending = value
      .split(",")
      .every(
        (part) =>
          part.split("-").length < 2 || Number(part.split("-")[0]) <= Number(part.split("-")[1])
      )
    if (value.length > CPUSET_MAX_LENGTH || !CPUSET.test(value) || !ascending)
      problems.cpuset = "Cores like 0-3,5: numbers and ascending ranges, comma separated."
    else cpuset = value
  }

  return Object.keys(problems).length > 0
    ? { limits: null, problems }
    : {
        limits: {
          memoryLimitMib,
          cpuLimitMillicores,
          memoryReservationMib,
          memorySwapMib,
          cpuShares,
          cpuset,
        },
        problems: null,
      }
}

/** `512 MB · 0.5 CPU` (only the limits set); null when none is. */
export function limitsSummary(limits: DockerResourceLimits | null | undefined): string | null {
  const parts: string[] = []
  const mib = limits?.memoryLimitMib ?? null
  if (mib !== null) parts.push(mib % MIB_PER_GIB === 0 ? `${mib / MIB_PER_GIB} GB` : `${mib} MB`)
  const millicores = limits?.cpuLimitMillicores ?? null
  if (millicores !== null) parts.push(`${millicores / MILLICORES_PER_CORE} CPU`)
  return parts.length > 0 ? parts.join(" · ") : null
}

const DETAIL_FIELDS: Record<string, keyof LimitsForm> = {
  "limits.memoryLimitMib": "memory",
  "limits.cpuLimitMillicores": "cpu",
  "limits.memoryReservationMib": "reservation",
  "limits.memorySwapMib": "swap",
  "limits.cpuShares": "shares",
  "limits.cpuset": "cpuset",
}

/** The Api's validation details on `limits.*` as form problems (by `LimitsForm` field); empty when none. */
export function limitsProblems(
  details: Record<string, string[]> | null | undefined
): Record<string, string> {
  const problems: Record<string, string> = {}
  for (const [key, messages] of Object.entries(details ?? {})) {
    const field = DETAIL_FIELDS[key]
    if (field && messages[0]) problems[field] = messages[0]
  }
  return problems
}
