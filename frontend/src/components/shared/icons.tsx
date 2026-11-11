import {
  Check,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Copy,
  Download,
  Eye,
  EyeOff,
  FileCode,
  Info,
  KeyRound,
  type LucideIcon,
  Moon,
  MoreVertical,
  Pause,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Scaling,
  ScrollText,
  Search,
  SquareTerminal,
  Sun,
  Trash2,
  TriangleAlert,
  Undo2,
  UserRound,
  X,
} from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * Action icons by meaning. Pages and components use these names (`<Icon name="edit" />`, `<IconButton icon="edit" />`)
 * instead of importing an icon library, so changing an icon, or the library, happens here only.
 */
export const ICONS = {
  detail: Info,
  edit: Pencil,
  viewYaml: FileCode,
  delete: Trash2,
  logs: ScrollText,
  shell: SquareTerminal,
  refresh: RefreshCw,
  restart: RotateCcw,
  scale: Scaling,
  close: X,
  show: Eye,
  hide: EyeOff,
  add: Plus,
  addKey: KeyRound,
  undo: Undo2,
  copy: Copy,
  copied: Check,
  download: Download,
  more: MoreVertical,
  search: Search,
  play: Play,
  pause: Pause,
  first: ChevronsLeft,
  previous: ChevronLeft,
  next: ChevronRight,
  last: ChevronsRight,
  account: UserRound,
  themeDark: Moon,
  themeLight: Sun,
  warning: TriangleAlert,
} satisfies Record<string, LucideIcon>

export type IconName = keyof typeof ICONS

/** A registry icon; decorative (hidden from screen readers): the surrounding control carries the label. */
export function Icon({
  name,
  className,
  ...props
}: { name: IconName; className?: string } & Omit<React.SVGProps<SVGSVGElement>, "ref" | "name">) {
  const Component = ICONS[name]
  return <Component aria-hidden className={cn(className)} {...props} />
}
