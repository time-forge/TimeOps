import {
  Activity,
  ArrowRightLeft,
  BellRing,
  Box,
  Boxes,
  CalendarClock,
  Container,
  FileCode,
  Folder,
  FolderTree,
  GitBranch,
  Globe,
  Hammer,
  HardDrive,
  KeyRound,
  LayoutDashboard,
  LayoutGrid,
  Layers,
  ListChecks,
  LockKeyhole,
  Network,
  Repeat,
  ScrollText,
  Server,
  ServerCog,
  Settings,
  ShieldCheck,
  SquareStack,
  Package,
  Store,
  TriangleAlert,
  UserCog,
  Users,
  Variable,
  Wrench,
  type LucideIcon,
} from "lucide-react"

import type { RuntimeMode } from "@/@types/models"
import { showsRuntime, type Runtime } from "@/lib/runtime-mode"

// Global level (docs/ui.md "Navigation"). Planned modules are listed with `soon` (one line on what they will do):
// the sidebar shows them dimmed with a "Soon" badge and no link, and the ⌘K menu leaves them out. When a page ships,
// replace `soon` with its route.
export type GlobalRoute =
  | "/"
  | "/servers"
  | "/files"
  | "/clusters"
  | "/docker-hosts"
  | "/docker-apps"
  | "/docker-templates"
  | "/domains"
  | "/applications"
  | "/variables"
  | "/secrets"
  | "/credentials"
  | "/environments"
  | "/audit"
  | "/monitoring"
  | "/repositories"
  | "/builds"
  | "/charts"
  | "/runs"
  | "/users"
  | "/roles"
  | "/settings"

/** `commandTitle`: the ⌘K name when the sidebar's short one needs its section ("Apps" → "Docker apps"). */
export type GlobalNavItem = { title: string; icon: LucideIcon; commandTitle?: string } & (
  { to: GlobalRoute; soon?: never } | { to?: never; soon: string }
)

/** A navigation entry with a page (not a planned one). */
export type GlobalNavLink = Extract<GlobalNavItem, { to: GlobalRoute }>

export const isNavLink = (item: GlobalNavItem): item is GlobalNavLink => item.to !== undefined

/**
 * `runtime`: the section belongs to one runtime and is hidden when the workspace's runtime mode is the other one
 * (Settings → Navigation, `lib/runtime-mode.ts`); sections without it are shared and always shown.
 * `systemAdminOnly`: installation-wide pages, hidden from everyone else (the Api refuses them too).
 */
export type GlobalNavSection = {
  label?: string
  runtime?: Runtime
  systemAdminOnly?: boolean
  items: GlobalNavItem[]
}

export const globalNav: GlobalNavSection[] = [
  {
    // Environments are shared by every runtime (Docker and Kubernetes apps pick one), so they sit with Overview.
    items: [
      { title: "Overview", to: "/", icon: LayoutDashboard },
      { title: "Environments", to: "/environments", icon: SquareStack },
    ],
  },
  {
    label: "Infrastructure",
    items: [
      { title: "Servers", to: "/servers", icon: Server },
      { title: "Files", to: "/files", icon: Folder },
    ],
  },
  {
    label: "Docker",
    runtime: "docker",
    items: [
      { title: "Hosts", commandTitle: "Docker hosts", to: "/docker-hosts", icon: Container },
      { title: "Apps", commandTitle: "Docker apps", to: "/docker-apps", icon: LayoutGrid },
      {
        title: "Templates",
        commandTitle: "Docker templates",
        to: "/docker-templates",
        icon: Layers,
      },
    ],
  },
  {
    label: "Kubernetes",
    runtime: "kubernetes",
    items: [
      { title: "Clusters", to: "/clusters", icon: Boxes },
      { title: "Apps", commandTitle: "Kubernetes apps", to: "/applications", icon: LayoutGrid },
      { title: "Charts", to: "/charts", icon: Package },
      { title: "Catalog", icon: Store, soon: "Ready-made applications installed in one click" },
    ],
  },
  {
    label: "Source & build",
    items: [
      { title: "Repositories", to: "/repositories", icon: GitBranch },
      { title: "Builds", to: "/builds", icon: Hammer },
      { title: "Registries", icon: Container, soon: "Container registries builds push to" },
    ],
  },
  {
    label: "Networking",
    items: [
      { title: "Domains", to: "/domains", icon: Globe },
      { title: "Certificates", icon: ShieldCheck, soon: "TLS certificates issued and renewed" },
    ],
  },
  {
    label: "Observe",
    items: [
      { title: "Runs", to: "/runs", icon: ListChecks },
      { title: "Monitoring", to: "/monitoring", icon: Activity },
      { title: "Audit log", to: "/audit", icon: ScrollText },
      {
        title: "Alerts",
        icon: BellRing,
        soon: "Thresholds and notifications (Slack, email, webhook)",
      },
    ],
  },
  {
    label: "Security",
    items: [
      { title: "Variables", to: "/variables", icon: Variable },
      { title: "Secrets", to: "/secrets", icon: KeyRound },
      { title: "Credentials", to: "/credentials", icon: LockKeyhole },
    ],
  },
  {
    label: "User management",
    systemAdminOnly: true,
    items: [
      { title: "Users", to: "/users", icon: Users },
      { title: "Roles", to: "/roles", icon: UserCog },
    ],
  },
]

/** The global sections the runtime mode shows and the signed-in user may open. */
export const visibleGlobalNav = (mode: RuntimeMode, systemAdmin: boolean) =>
  globalNav.filter(
    (section) => showsRuntime(mode, section.runtime) && (systemAdmin || !section.systemAdminOnly)
  )

export const globalFooterNav: GlobalNavItem[] = [
  // Hidden until it is built (roadmap "Administration"); restore with its `Plug` icon import:
  // { title: "Integrations", icon: Plug, soon: "Git providers, DNS providers, notification channels" },
  { title: "Settings", to: "/settings", icon: Settings },
]

// Cluster level. `page` is the URL segment under /clusters/$clusterId ("" = overview). Pages without their
// own route file render the generic placeholder route ($resource).
export type ClusterNavItem = {
  title: string
  page: string
  icon: LucideIcon
  provisionedOnly?: boolean
}

export const clusterNav: { label: string; items: ClusterNavItem[] }[] = [
  {
    label: "Cluster",
    items: [
      { title: "Overview", page: "", icon: LayoutDashboard },
      { title: "Nodes", page: "nodes", icon: Server },
      { title: "Namespaces", page: "namespaces", icon: FolderTree },
      { title: "Events", page: "events", icon: TriangleAlert },
    ],
  },
  {
    label: "Workloads",
    items: [
      { title: "Deployments", page: "deployments", icon: Layers },
      { title: "Pods", page: "pods", icon: Box },
      { title: "StatefulSets", page: "statefulsets", icon: Boxes },
      { title: "DaemonSets", page: "daemonsets", icon: Repeat },
      { title: "Jobs", page: "jobs", icon: CalendarClock },
    ],
  },
  {
    label: "Network",
    items: [
      { title: "Services", page: "services", icon: Network },
      { title: "Ingresses", page: "ingresses", icon: Globe },
    ],
  },
  {
    label: "Config & Storage",
    items: [
      { title: "ConfigMaps", page: "configmaps", icon: FileCode },
      { title: "Secrets", page: "secrets", icon: KeyRound },
      { title: "Volume claims", page: "pvcs", icon: HardDrive },
    ],
  },
  {
    label: "Tools & Diagnostics",
    items: [{ title: "Port forwards", page: "port-forwards", icon: ArrowRightLeft }],
  },
  {
    label: "Provisioning",
    items: [
      { title: "Nodes & versions", page: "provisioning", icon: ServerCog, provisionedOnly: true },
      { title: "Apply", page: "apply", icon: Wrench, provisionedOnly: true },
    ],
  },
]

export const clusterPages = clusterNav.flatMap((section) => section.items)

export const findClusterPage = (page: string) => clusterPages.find((item) => item.page === page)

// Docker host level: pages under /docker-hosts/$hostId, read from the host's daemon (Docker API over SSH).
export type DockerHostNavItem = {
  title: string
  page: "overview" | "containers" | "images" | "volumes" | "networks"
  icon: LucideIcon
}

export const dockerHostNav: DockerHostNavItem[] = [
  { title: "Overview", page: "overview", icon: LayoutDashboard },
  { title: "Containers", page: "containers", icon: Container },
  { title: "Images", page: "images", icon: Layers },
  { title: "Volumes", page: "volumes", icon: HardDrive },
  { title: "Networks", page: "networks", icon: Network },
]
