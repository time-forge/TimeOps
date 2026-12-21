/** What the Api calls a permission (TimeOps.Domains Permissions), in words for the Roles tab. */
export type PermissionInfo = {
  value: string
  label: string
  description: string
  /** Why to think twice before granting it. */
  warning?: string
}

export type PermissionGroup = { title: string; permissions: PermissionInfo[] }

const PERMISSION_GROUPS: PermissionGroup[] = [
  {
    title: "Applications",
    permissions: [
      {
        value: "apps.deploy",
        label: "Deploy",
        description: "Plan, apply, start, stop, restart and scale existing applications.",
      },
      {
        value: "apps.deploy_protected",
        label: "Deploy to protected environments",
        description: "The same where the environment is protected. Needs Deploy too.",
        warning: "Reaches production if that is what you protect.",
      },
      {
        value: "apps.edit",
        label: "Create and edit",
        description: "Create, change, uninstall and delete applications.",
        warning:
          "Close to root on the host: a compose file or chart can mount its disk and print secrets.",
      },
    ],
  },
  {
    title: "Builds and repositories",
    permissions: [
      {
        value: "builds.run",
        label: "Run builds",
        description:
          "Start, cancel and repeat builds of saved repositories; run pipelines (one that deploys also needs Deploy).",
      },
      {
        value: "pipelines.edit",
        label: "Edit pipelines",
        description: "Create, change and delete pipelines. Running one needs Run builds.",
      },
      {
        value: "repositories.edit",
        label: "Edit repositories",
        description: "Add, change, test and delete source repositories.",
        warning: "Also allows building from a folder of the TimeOps machine.",
      },
    ],
  },
  {
    title: "Infrastructure",
    permissions: [
      {
        value: "servers.edit",
        label: "Servers",
        description: "Add, change and delete servers; run provisioning profiles on them.",
        warning: "A profile can run any command on the server.",
      },
      {
        value: "docker.edit",
        label: "Docker hosts",
        description:
          "Docker hosts, their proxy, containers, images, volumes and networks. Includes deleting them.",
        warning: "Also reaches applications in protected environments.",
      },
      {
        value: "clusters.edit",
        label: "Clusters",
        description: "Clusters and every object on them, through forms or YAML.",
        warning: "Also reaches applications in protected environments.",
      },
      {
        value: "domains.edit",
        label: "Domains",
        description: "Domains of Docker applications and base domains.",
        warning: "Also reaches applications in protected environments.",
      },
      {
        value: "environments.edit",
        label: "Environments",
        description: "Create, change, order and delete environments.",
      },
    ],
  },
  {
    title: "Direct access",
    permissions: [
      {
        value: "terminal.use",
        label: "Terminal",
        description: "Open a shell on a server, in a pod or in a container.",
        warning: "Gives everything the server's login can do, protected applications included.",
      },
      {
        value: "files.use",
        label: "Server files",
        description: "Browse, download, upload, rename and delete files on servers.",
        warning: "Reaches every file the server's login can read, secrets on disk included.",
      },
    ],
  },
  {
    title: "Secrets and credentials",
    permissions: [
      {
        value: "secrets.reveal",
        label: "See secret values",
        description: "Show values in clear text. Names are visible to everyone.",
        warning: "A value someone has seen cannot be taken back, only replaced.",
      },
      {
        value: "secrets.edit",
        label: "Edit secrets",
        description: "Create, change and delete secrets and variable groups.",
      },
      {
        value: "variables.edit",
        label: "Edit variables",
        description: "Create, change and delete variables.",
      },
      {
        value: "credentials.edit",
        label: "Edit credentials",
        description: "Add, change and delete the logins for servers and Git.",
      },
    ],
  },
  {
    title: "Workspace",
    permissions: [
      {
        value: "workspace.edit",
        label: "Workspace settings",
        description: "Change the workspace's name and settings.",
      },
    ],
  },
]

const KNOWN = new Set(PERMISSION_GROUPS.flatMap((g) => g.permissions.map((p) => p.value)))

/** The groups to show. A permission of the Api this page has no words for yet still shows, by its name. */
export function permissionGroups(available: string[]): PermissionGroup[] {
  const groups = PERMISSION_GROUPS.map((g) => ({
    ...g,
    permissions: g.permissions.filter((p) => available.includes(p.value)),
  }))
  const other = available.filter((value) => !KNOWN.has(value))
  return [
    ...groups,
    {
      title: "Other",
      permissions: other.map((value) => ({ value, label: value, description: "" })),
    },
  ].filter((g) => g.permissions.length > 0)
}
