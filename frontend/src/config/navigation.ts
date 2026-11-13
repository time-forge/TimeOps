import {
  ArrowRightLeft,
  Box,
  Boxes,
  CalendarClock,
  FileCode,
  FolderTree,
  GitBranch,
  Globe,
  HardDrive,
  KeyRound,
  LayoutDashboard,
  Layers,
  ListChecks,
  LockKeyhole,
  Network,
  Repeat,
  Server,
  ServerCog,
  Settings,
  TriangleAlert,
  Wrench,
  type LucideIcon,
  LayoutGrid,
} from "lucide-react"

// Global level (docs/ui.md "Navigation"). Sections for later phases (Delivery, Networking, Integrations)
// are added here when their pages exist: unbuilt features are hidden, not shown as "coming soon".
export type GlobalRoute =
  | "/"
  | "/servers"
  | "/clusters"
  | "/applications"
  | "/secrets"
  | "/credentials"
  | "/repositories"
  | "/runs"
  | "/settings"

export type GlobalNavItem = { title: string; to: GlobalRoute; icon: LucideIcon }

export const globalNav: { label?: string; items: GlobalNavItem[] }[] = [
  { items: [{ title: "Overview", to: "/", icon: LayoutDashboard }] },
  {
    label: "Infrastructure",
    items: [
      { title: "Servers", to: "/servers", icon: Server },
      { title: "Clusters", to: "/clusters", icon: Boxes },
      { title: "Applications", to: "/applications", icon: LayoutGrid },
      { title: "Secrets", to: "/secrets", icon: KeyRound },
      { title: "Credentials", to: "/credentials", icon: LockKeyhole },
    ],
  },
  { label: "Delivery", items: [{ title: "Repositories", to: "/repositories", icon: GitBranch }] },
  { label: "Activity", items: [{ title: "Runs", to: "/runs", icon: ListChecks }] },
]

export const globalFooterNav: GlobalNavItem[] = [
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
