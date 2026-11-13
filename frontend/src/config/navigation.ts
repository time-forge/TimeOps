import {
  Activity,
  ArrowRightLeft,
  BellRing,
  Box,
  Boxes,
  CalendarClock,
  Container,
  DatabaseBackup,
  FileCode,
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
  Plug,
  Repeat,
  ScrollText,
  Server,
  ServerCog,
  Settings,
  ShieldCheck,
  SquareStack,
  Store,
  TriangleAlert,
  Users,
  Wrench,
  type LucideIcon,
} from "lucide-react"

// Global level (docs/ui.md "Navigation"). Planned modules are listed with `soon` (one line on what they will do):
// the sidebar shows them dimmed with a "Soon" badge and no link, and the ⌘K menu leaves them out. When a page ships,
// replace `soon` with its route.
export type GlobalRoute =
  | "/"
  | "/servers"
  | "/clusters"
  | "/applications"
  | "/secrets"
  | "/credentials"
  | "/environments"
  | "/audit"
  | "/monitoring"
  | "/repositories"
  | "/runs"
  | "/settings"

export type GlobalNavItem = { title: string; icon: LucideIcon } & (
  { to: GlobalRoute; soon?: never } | { to?: never; soon: string }
)

/** A navigation entry with a page (not a planned one). */
export type GlobalNavLink = Extract<GlobalNavItem, { to: GlobalRoute }>

export const isNavLink = (item: GlobalNavItem): item is GlobalNavLink => item.to !== undefined

export const globalNav: { label?: string; items: GlobalNavItem[] }[] = [
  { items: [{ title: "Overview", to: "/", icon: LayoutDashboard }] },
  {
    label: "Infrastructure",
    items: [
      { title: "Servers", to: "/servers", icon: Server },
      { title: "Clusters", to: "/clusters", icon: Boxes },
    ],
  },
  {
    label: "Applications",
    items: [
      { title: "Applications", to: "/applications", icon: LayoutGrid },
      { title: "Environments", to: "/environments", icon: SquareStack },
      { title: "Catalog", icon: Store, soon: "Ready-made applications installed in one click" },
    ],
  },
  {
    label: "Source & build",
    items: [
      { title: "Repositories", to: "/repositories", icon: GitBranch },
      { title: "Builds", icon: Hammer, soon: "Build images from a Dockerfile (BuildKit) on push" },
      { title: "Registries", icon: Container, soon: "Container registries builds push to" },
    ],
  },
  {
    label: "Networking",
    items: [
      { title: "Domains", icon: Globe, soon: "Point domains at applications" },
      { title: "Certificates", icon: ShieldCheck, soon: "TLS certificates issued and renewed" },
    ],
  },
  {
    label: "Data protection",
    items: [
      { title: "Backups", icon: DatabaseBackup, soon: "Back up databases, volumes and clusters" },
      { title: "Schedules", icon: CalendarClock, soon: "Backup schedules and retention" },
    ],
  },
  {
    label: "Observe",
    items: [
      { title: "Runs", to: "/runs", icon: ListChecks },
      { title: "Audit log", to: "/audit", icon: ScrollText },
      {
        title: "Monitoring",
        to: "/monitoring",
        icon: Activity,
      },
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
      { title: "Secrets", to: "/secrets", icon: KeyRound },
      { title: "Credentials", to: "/credentials", icon: LockKeyhole },
    ],
  },
]

export const globalFooterNav: GlobalNavItem[] = [
  { title: "Users & roles", icon: Users, soon: "Invite people and manage their roles" },
  {
    title: "Integrations",
    icon: Plug,
    soon: "Git providers, DNS providers, notification channels",
  },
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
