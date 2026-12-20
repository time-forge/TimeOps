import {
  Activity,
  ArrowRightLeft,
  Box,
  Boxes,
  CalendarClock,
  Container,
  FileCode,
  Folder,
  FolderTree,
  GitBranch,
  Globe,
  Group,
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
  SlidersHorizontal,
  SquareStack,
  Package,
  TriangleAlert,
  UserCog,
  Users,
  Variable,
  Workflow,
  Wrench,
  type LucideIcon,
} from "lucide-react"

import type { RuntimeMode } from "@/@types/models"
import { showsRuntime, type Runtime } from "@/lib/runtime-mode"

// Global level (docs/ui.md "Navigation"). Planned modules are not listed: they live in docs/roadmap.md until their
// page ships.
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
  | "/variable-groups"
  | "/variables"
  | "/secrets"
  | "/credentials"
  | "/environments"
  | "/audit"
  | "/monitoring"
  | "/repositories"
  | "/builds"
  | "/pipelines"
  | "/charts"
  | "/runs"
  | "/users"
  | "/roles"
  | "/settings"

/** `commandTitle`: the ⌘K name when the sidebar's short one needs its section ("Apps" → "Docker apps"). */
export type GlobalNavItem = {
  title: string
  icon: LucideIcon
  to: GlobalRoute
  commandTitle?: string
}

/**
 * `runtime`: the section belongs to one runtime and is hidden when the workspace's runtime mode is the other one
 * (Settings → Navigation, `lib/runtime-mode.ts`); sections without it are shared and always shown. A runtime's
 * section holds only that runtime's pages, so hiding it never hides a shared one.
 * `systemAdminOnly`: installation-wide pages, hidden from everyone else (the Api refuses them too).
 * `collapsible`: the sidebar shows the section as one parent item (`label` + `icon`, the size of a page's item) whose
 * pages fold under it (closed until opened, remembered per browser, open while it holds the current page); for sections
 * opened less often, listed together after the others. ⌘K lists its pages either way. Never on a runtime's section.
 */
export type GlobalNavSection = {
  label?: string
  runtime?: Runtime
  systemAdminOnly?: boolean
  collapsible?: boolean
  /** The parent item's icon of a `collapsible` section. */
  icon?: LucideIcon
  items: GlobalNavItem[]
}

export const globalNav: GlobalNavSection[] = [
  { items: [{ title: "Overview", to: "/", icon: LayoutDashboard }] },
  {
    label: "Infrastructure",
    items: [
      { title: "Servers", to: "/servers", icon: Server },
      { title: "Files", to: "/files", icon: Folder },
      // Shared by both runtimes (Docker domains now, cluster domains later), so not in a runtime's section.
      { title: "Domains", to: "/domains", icon: Globe },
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
    ],
  },
  {
    label: "Build",
    items: [
      { title: "Repositories", to: "/repositories", icon: GitBranch },
      { title: "Builds", to: "/builds", icon: Hammer },
      { title: "Pipelines", to: "/pipelines", icon: Workflow },
    ],
  },
  {
    label: "Observe",
    items: [
      { title: "Runs", to: "/runs", icon: ListChecks },
      { title: "Monitoring", to: "/monitoring", icon: Activity },
      { title: "Audit log", to: "/audit", icon: ScrollText },
    ],
  },
  {
    // What apps of every runtime read: the environment they run in, groups of values and secrets, values, secrets, logins.
    label: "Configuration",
    collapsible: true,
    icon: SlidersHorizontal,
    items: [
      { title: "Environments", to: "/environments", icon: SquareStack },
      { title: "Variable groups", to: "/variable-groups", icon: Group },
      { title: "Variables", to: "/variables", icon: Variable },
      { title: "Secrets", to: "/secrets", icon: KeyRound },
      { title: "Credentials", to: "/credentials", icon: LockKeyhole },
    ],
  },
  {
    label: "Administration",
    systemAdminOnly: true,
    collapsible: true,
    icon: ShieldCheck,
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

/** True when `pathname` is the page of `to` or one under it. */
export const isNavActive = (to: GlobalRoute, pathname: string) =>
  to === "/" ? pathname === "/" : pathname === to || pathname.startsWith(`${to}/`)

/** Listed last in the menu, after the folding sections (not pinned to the bottom of the sidebar). */
export const globalSettingsNav: GlobalNavItem[] = [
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
