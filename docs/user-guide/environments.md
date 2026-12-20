# Environments

An **environment** is a stage your applications belong to: `dev`, `staging`, `production`, or any name you like
(`N8n dev env`). Each application picks one. Environments let you:

- filter applications by stage;
- protect production from a careless click;
- keep applications in the right cluster, namespace or Docker host;
- keep production secrets away from everything else.

The same chart can run in every environment. Create one application per environment, each with:

- the same source;
- its own cluster or namespace;
- its own values (domain, replicas…);
- its own variable group (same secret names, other values).

Your workspace is the project: environments live directly in it. Kubernetes applications and Docker apps use the same
environments: `production` can label a chart on a cluster and a compose app on a Docker host.

## The environment dialog, field by field

Open **Environments** (under **Overview** in the menu) and click **New environment** (or the pencil on a row).

```
┌──────────────────────────────────────────────────────────────────────┐
│ New environment                                                      │
│                                                                      │
│ Name                                         Colour                  │
│ [ production                             ]   [● Red        ]  ← ①   │
│                                                                      │
│ Description (optional)                                               │
│ [ Customer-facing workloads                                  ]  ← ②  │
│                                                                      │
│ [✓] Protected                                                  ← ③  │
│     Apply and uninstall of its applications ask for the              │
│     environment's name. Plan never does.                             │
│                                                                      │
│ Where it applies                                   [ + Add rule ]    │
│  where            namespace pattern      kind                        │
│ [ Any cluster ▾ ] [ prd-*            ]  [ Only    ▾ ]  ✕   ← ④     │
│ [ docker-prod ▾ ]   Every app on the host [ Only    ▾ ]  ✕           │
│    (a)               (b)                   (c)                       │
│                                                                      │
│                                          [ Cancel ]  [ Create ]      │
└──────────────────────────────────────────────────────────────────────┘
```

### ① Name and colour

| Field | What it does |
|---|---|
| **Name** | Up to 100 characters, any text. Unique in the workspace, ignoring case and spaces (`Dev ` and `dev` are the same name). It can be renamed at any time. A protected environment asks you to type this name. |
| **Colour** | The badge shown next to applications, runs and lists. **Presets** has the theme colours, which adapt to light and dark mode, plus a few fixed ones. **Custom** lets you pick any colour on the colour area or type `#rrggbb`. |

### ② Description

A note for your team (up to 500 characters), shown under the name in the list.

### ③ Protected

A safety lock for environments where a mistake is expensive, usually production.

| Action on an application of this environment | Protected | Not protected |
|---|---|---|
| **Plan** (only reads the cluster or the Docker host) | runs at once | runs at once |
| **Apply / Install** | type the environment's name | click to confirm |
| **Uninstall** | type the environment's name | type the application's name |
| **Rollback** (history) and **Apply again** (run page); Docker: **Apply this plan** | type the environment's name | click to confirm |
| Docker: **Delete** with **Uninstall first** | type the environment's name | type the app's name |
| Docker: **Start**, **Stop**, **Restart** | click to confirm (not a run) | click to confirm |
| **Save and apply** a changed secret | listed but **unchecked**; tick it on purpose (that tick is the confirmation) | checked by default |

The name is compared ignoring case: for `Production` you can type `production`.

### ④ Where it applies (rules)

A rule links a **place** where applications run to this environment. Each row has three parts:

| Part | Meaning | Examples |
|---|---|---|
| **(a) Where** | A cluster (Kubernetes) or a Docker host. **Any cluster** = all clusters of the workspace; **Any Docker host** = all Docker hosts. Clusters show when the Kubernetes menus are on (or you have clusters), Docker hosts when the Docker menus are on (or you have hosts). | `Any cluster`, `prod-cluster`, `Any Docker host`, `docker-prod` |
| **(b) Namespace pattern** | Cluster rules: which namespaces. `*` stands for "any characters". The whole name must match. A Docker host has no namespaces: the rule covers every app on it. | `*` = every namespace · `prd-*` = `prd-apps`, `prd-n8n`… · `n8n` = exactly `n8n` · `*-prd` = `shop-prd`, `crm-prd`… |
| **(c) Kind** | What the rule does there. | **Default** or **Only** |

The two kinds:

- **Default**: a suggestion. When you create an application in a matching place, the **Environment** field is
  filled in with this environment. You can still pick another one.
- **Only**: a requirement. Applications in a matching place **must** use this environment (or another environment
  whose Only rule also matches). Saving one with any other environment, or with none, is refused with a message
  naming the allowed environments.

No rule at all is fine: you then pick the environment by hand on each application.

Reading a row aloud helps. `[ Any cluster ] [ prd-* ] [ Only ]` reads: *"on any cluster, applications in a namespace
starting with `prd-` must be production."*

#### Common setups

| You run | Rules to add |
|---|---|
| **One cluster per environment** | On `production`: `prod-cluster`, `*`, **Only**. On `dev`: `dev-cluster`, `*`, **Default** |
| **One cluster, a namespace per environment** (`dev-apps`, `prd-apps`) | On `dev`: `main`, `dev-*`, **Default**. On `production`: `main`, `prd-*`, **Only** |
| **Mostly dev, a few production apps** | On `dev`: `Any cluster`, `*`, **Default**. Pick `production` by hand where needed |
| **Production must never be outside its namespaces** | On `production`: `Any cluster`, `prd-*`, **Only**, plus **Protected** |
| **One Docker host per environment** | On `production`: `docker-prod`, **Only**. On `dev`: `docker-dev`, **Default** |

#### When several rules match

- **Default**: the most specific rule wins.
  1. An exact namespace (`prd-apps`) beats a pattern (`prd-*`).
  2. Among patterns, a longer fixed part beats a shorter one (`prd-*` beats `*`).
  3. A rule naming a cluster (or Docker host) beats **Any cluster** (or **Any Docker host**).
  4. If it is still a tie, the environment higher in the list wins.
- **Only**: every matching Only rule counts. The application may use any of those environments.
- Cluster rules never apply to Docker apps, and Docker host rules never apply to Kubernetes applications.

#### Rules are checked when an application is saved

Adding an Only rule does not touch applications that already exist. An application that is now in the wrong place
keeps running. The Environments page shows it as **N outside its rules** next to the application count. Open the
application, pick an allowed environment and save.

## The Environments list

| Column | Meaning |
|---|---|
| **Environment** | Badge in its colour; a lock when protected; the description below |
| **Rules** | Every rule as `Kind: cluster / pattern` or `Kind: Docker host` (hover for the full list) |
| **Applications** | How many applications use it, per runtime (`2 Kubernetes · 1 Docker`). An amber **outside its rules** badge counts the ones an Only rule now refuses |
| **Order** | Arrows to move it up or down. The order is the promotion path, dev first and production last; later releases promote versions along it |

## Pick an environment on an application

In **New application** (or the application's **Details**), use the **Environment** field:

- After you choose the cluster and type the namespace, the field is **pre-filled** by the Default rules. Once you
  pick a value yourself, the rules stop changing it.
- Where an Only rule matches, only the allowed environments are offered.
- **No environment** is allowed where no Only rule matches.
- **New environment…** (last item) opens the environment dialog without leaving the form; the new environment is
  selected once created.

The applications list has an **Environment** column (`—` = none) and an environment filter next to the cluster filter.

Docker apps work the same way: the **Environment** field of a new Docker app (and of its **Configuration** tab)
follows the rules of the chosen Docker host, and the Docker apps list has the same column and filter. See
[Docker apps](docker-apps.md#environment).

## Variable groups by environment

In **Configuration → Secrets → Groups**, a scope of a group can name an environment (Kubernetes applications only for now;
Docker apps attach only groups without scopes) (the **Environment** column of the
scope row; **Any environment** = no limit). A group scoped to `production` can only be attached to applications of
`production`, so a dev application can never read production passwords. The check runs when the application is saved
and again before every run.

## Delete an environment

Click the bin on its row and type its name.

- Its applications **keep running**. They lose the environment, and with it its rules and protection.
- It **cannot be deleted** while a variable group scope names it. Deleting it would let that group be used anywhere.
  Change the scope first; the error message names the groups.

## Example: n8n in dev and production

1. Create `dev` (green, rule `main` / `dev-*` / Default) and `production` (red, **Protected**, rule `main` / `prd-*`
   / Only).
2. Variable groups:
   - `automation-dev`, scoped to environment `dev`;
   - `automation-prod`, scoped to environment `production`.
   Both hold `N8N_ENCRYPTION_KEY` and `DB_PASSWORD` with different values.
3. Application `n8n` in namespace `dev-n8n`:
   - **Environment** fills itself with `dev`;
   - attach `automation-dev`;
   - values: the dev domain.
4. Application `n8n` in namespace `prd-n8n`:
   - **Environment** must be `production` (the Only rule);
   - attach `automation-prod`;
   - values: the production domain.
5. Apply the dev one with a click. The production one asks you to type `production`.
