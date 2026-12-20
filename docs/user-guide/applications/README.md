# Applications

An application installs a Helm chart or plain YAML into **one namespace of one cluster** and keeps it in the state
you described. Every change goes through a **plan** (what would change) and an **apply** (make the change).

## Before you start

- The cluster is added under **Clusters** and its **Test** succeeds.
- For Helm and OCI sources, the TimeOps server needs the `helm` command (your administrator installs it once).
- Know the chart's exact **version**. `latest` is not accepted: an application always deploys a pinned version.

## Choose a source

| Source          | Use it when                                                                             | Guide                                    |
| --------------- | --------------------------------------------------------------------------------------- | ---------------------------------------- |
| Helm repository | The chart is published in a Helm repository (`https://…`, has an `index.yaml`)          | [helm-repository.md](helm-repository.md) |
| OCI registry    | The chart is published in a container registry (`oci://…`): Docker Hub, GHCR, Harbor, … | [oci-registry.md](oci-registry.md)       |
| Plain YAML      | You have Kubernetes manifests and no chart                                              | Paste them in **Manifests**              |
| Git repository  | Your chart or manifests live in a Git repository (GitHub, GitLab, …), public or private | [git.md](git.md)                         |

The chart's documentation usually says which one it uses (`helm repo add …` = Helm repository,
`helm install … oci://…` = OCI registry). Many charts are published both ways.

## Create an application

**Applications → New application**. The form is in four parts. Only the first two are needed for most charts.

### 1. Where it runs

| Field       | Meaning                                                                                                                                                                                                                                                                                                |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Cluster     | Where it is installed (with its Kubernetes version). Chosen for you when the workspace has one. **Cannot change later.**                                                                                                                                                                               |
| Name        | Up to 53 characters. Labels every object the application owns. Filled from the chart name when empty. **Cannot change later.**                                                                                                                                                                         |
| Namespace   | Pick one of the cluster's namespaces, or type a new name (**Create …**). A new namespace is created on the first apply. Up to 63 characters. **Cannot change later.**                                                                                                                                  |
| Environment | The stage it belongs to (`dev`, `production`…; see [Environments](../environments.md)). Pre-filled by the environment rules once cluster and namespace are set. Where an _Only_ rule matches, only its environments are offered. A protected environment asks for its name before apply and uninstall. |

### 2. What it installs

| Field        | Meaning                                                                                                                                                                                                                                                                                                                                 |
| ------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Source       | Helm repository, OCI registry, Plain YAML or Git repository (see the guides above).                                                                                                                                                                                                                                                     |
| Variable group | Where `${{ secrets.NAME }}` takes its values: the picked group first, then **`default`**, which every application shares. Leave it on `default` when the application has no values of its own; pick the environment's group (for example `automation-prod`) otherwise. See [Passwords and other secrets](#passwords-and-other-secrets). |
| Values       | Your chart values in YAML. Optional: empty = the chart's defaults. **Insert secret** writes a `${{ secrets.NAME }}` reference at the cursor; it lists only the secrets the picked group and `default` provide. (Plain YAML shows **Manifests** instead.)                                                                                |

### 3. Advanced (closed by default)

**Advanced** holds settings most applications never change. When it is closed, its header still sums up what is set
inside, for example `Managed Secret: DB_PASSWORD · adopts existing objects · timeout 600s`. It opens by itself when a
field inside has an error.

| Setting                | Default | Turn it on / change it when…                                                                   |
| ---------------------- | ------- | ---------------------------------------------------------------------------------------------- |
| Managed Secret         | none    | the chart reads passwords from an **existing Kubernetes Secret** instead of from its values    |
| Adopt existing objects | off     | the objects **already exist** in the cluster and no application manages them                   |
| Overwrite secrets      | off     | you want the chart's Secret values to **replace** what is in the cluster on every apply        |
| Health timeout         | 300 s   | the application takes **longer than 5 minutes** to become healthy (big images, slow databases) |

#### Managed Secret

TimeOps creates and keeps **one Kubernetes Secret** in the application's namespace, holding the workspace secrets you
tick. Each secret name becomes one key.

- **Keys**: tick the secrets to include (`DB_PASSWORD`, `N8N_ENCRYPTION_KEY`…). The list shows what the picked group
  and `default` provide.
- **Secret name**: optional. Empty = `<application name>-secrets`, for example `n8n-secrets`.
- Every apply writes the current values. Changing a secret shows **secrets changed** on the application: **Plan**,
  then **Apply** (or **Save and apply** on the secret).
- Use it with charts that take an `existingSecret` value, or with YAML that reads `secretKeyRef` / `envFrom`:

```yaml
# values of a chart that reads an existing Secret
auth:
  existingSecret: n8n-secrets # the managed Secret
  secretKeys:
    passwordKey: DB_PASSWORD # a ticked key
```

Not needed when you write `${{ secrets.NAME }}` directly in the values: the chart then builds its own Secret.

#### Adopt existing objects

Off: an object that already exists in the namespace and that no TimeOps application manages is a **conflict**. Plan
lists it, and Apply stops before touching anything.

On: TimeOps **takes those objects over**. It labels them as this application's, applies the chart's version of
them, and from then on manages them like objects it created (they are pruned if they leave the chart).

Use it once when you move something installed earlier (with `helm install`, `kubectl apply` or another tool) under
TimeOps. Turn it off again after the first apply. Objects owned by **another TimeOps application** are never taken,
even when that application no longer exists: see [Conflicts with another application](#conflicts-with-another-application).

#### Overwrite secrets

Off (recommended): for a Kubernetes Secret that already exists in the cluster, **keys that already exist keep their
value**; only new keys are added. Charts that generate a random password on install (databases, Grafana…) therefore
keep the same password on every apply, instead of getting a new one that the data no longer matches.

On: every apply writes the chart's Secret data **as rendered**, replacing what is in the cluster. Use it when the
chart's values are the truth for that Secret and you want a change in the values to reach the cluster.

Values that come from `${{ secrets.NAME }}` and the **Managed Secret** are always written: this setting only concerns
values the chart itself puts in a Secret.

#### Health timeout (seconds)

After applying, TimeOps waits until the objects are **healthy**:

- Deployments, StatefulSets and DaemonSets: rolled out, with every replica ready.
- Jobs: succeeded at least once.
- PersistentVolumeClaims: bound.
- CRDs: established.

Other kinds count as healthy once applied. If that does not happen within the timeout, the run **fails**. The
objects stay as applied, and the run's log and the application page show which object is not ready.

From 30 to 3600 seconds. Raise it for slow starts (large images, databases that initialise on first boot). Lowering
it does not make anything faster; it only fails sooner.

### 4. Save

| Button | What it does |
|---|---|
| **Create & apply** (the main button) | Saves it and deploys it right away: the run page opens and lists the changes as it applies them. In a **protected** environment it asks for the environment's name first; Cancel creates nothing |
| **Create & plan** (also Enter) | Saves it and starts a Plan. Nothing is deployed: Plan only shows what Apply would change, and the run page offers **Apply** next |
| **Create draft** | Only saves it, for example to add the secrets it references first |

If the run cannot start (another run is active, for example), the application is saved all the same: its page opens, and
you start **Apply** there.

## Plan, then apply

1. **Plan** renders the chart and asks the cluster what would change, without changing anything. The run lists every
   object as `create`, `update`, `unchanged`, `prune` (it will be removed) or `conflict` (it exists and belongs to
   something else).
2. **Apply** does it, after you confirm (Plan never asks: it changes nothing): Render → Plan → Apply → Wait for
   health → Prune. The run page shows each step and a live log.
   The run fails if the objects are not healthy within the health timeout.

Only one application run per cluster can be active: starting another one while it runs is refused ("cluster is
busy"); start it again when the first one has finished. The same holds while the cluster's servers are being
provisioned.

## Health on the list

The **Applications** list shows each application's health: TimeOps checks every deployed application in the background
(every 5 minutes by default) and whenever its page is open. **degraded** means something is failing (a pod crash-loops
or cannot pull its image, a Job failed); hover the badge for the reason and the failing objects. **missing** means an
object TimeOps applied is gone from the cluster, **unknown** that the cluster could not be read (it is down, or its
credentials changed). The time next to the badge is the age of the last check.

## The application page

- **Status** (three columns): **App health** (the worst health of the application's objects, read live: Healthy,
  Progressing, Degraded, Missing…), **Sync status** (Synced to revision N, or OutOfSync when the source, values,
  groups or secrets changed and are not applied yet) and **Last sync** (the last apply run).
- **Topology** shows the objects as a graph: the application, its objects (Deployment, Service, ConfigMap…) and what
  the cluster created from them (ReplicaSets, Pods, EndpointSlices). **Tree view** shows the same as a list. The filter
  next to the name dims what does not match; **-** / **+** on a card hides or shows its children.
- In the graph: scroll to move, **Ctrl** (or **Cmd**) + scroll or a trackpad pinch to zoom, drag a card to move it.
  **Auto layout** arranges every card again (and undoes your moves); the **%** button fits the whole graph on screen.
- **Click a card** for its details: health and why, ready / restarts / images, labels, events, and the actions of the
  cluster pages: **View manifest**, **Logs** and **Shell** (pods), **Restart** and **Scale** (workloads), **Delete**.
  The ⋮ menu of a card has the same actions.
- The page refreshes every 5 seconds; **Refresh** reloads now or turns **Live** off.

## Go back to an earlier version

**History and rollback** lists every run. **Rollback** on an earlier successful apply deploys that run's source,
version, values and variable groups again (secrets take their current values). The application's saved source does not
change, so the next **Apply** deploys it again: to stay on the earlier version, set it in **Details** and **Save**.

## Change an application

Open **Details**, edit the source or the values and **Save**. Saving deploys nothing: the status shows **OutOfSync**;
run **Plan** to see the difference, then **Apply**.

Changes made by hand in the cluster (scaling, editing YAML on the cluster pages) are kept until the next apply, which
restores every field the chart sets. TimeOps warns about this on the cluster pages of objects an application owns.

## Passwords and other secrets

Never write a password in the values. Create it under **Secrets** (for example `DB_PASSWORD`) and reference it:

```yaml
auth:
  password: ${{ secrets.DB_PASSWORD }}
```

The **Insert secret** picker above the values editor writes the reference for you. The value is filled in on every
run and is never stored with the application, its runs or its logs.

### Charts that reference secrets themselves

If you maintain the chart, its own `values.yaml` or templates may hold the reference too. TimeOps fills it in after
rendering, **only inside a Secret** (in `stringData`, or in `data` through `b64enc`):

```yaml
# templates/secret.yaml in your chart
apiVersion: v1
kind: Secret
metadata:
  name: {{ .Release.Name }}-env
stringData:
  DB_PASSWORD: {{ .Values.dbPassword | quote }}

# values.yaml in your chart
dbPassword: ${{ secrets.DB_PASSWORD }}
```

- TimeOps only sees these references when a run renders the chart. A misspelled name is therefore reported by **Plan**,
  not when you save. Nothing is applied when that happens.
- A reference that ends up outside a Secret (a Deployment's `env.value`, a ConfigMap) stops the run. Put the value in
  a Secret and read it with `secretKeyRef`. A value that is not secret can be a [variable](../variables.md), which works
  there.
- To keep the text `${{ … }}` as it is, write `$${{ … }}`.

### One chart, several environments: variable groups

Secrets and [variables](../variables.md) live in **groups**. Every workspace has a `default` group; create more on **Configuration → Variable groups**, typically one
per environment, and give each the **same secret names** with different values:

| Group        | `DB_PASSWORD`           |
| ------------ | ----------------------- |
| `dev`        | the dev password        |
| `production` | the production password |

On the application, **Variable group** picks one group. The values stay identical in every environment
(`${{ secrets.DB_PASSWORD }}`); only the picked group changes: `dev` on the dev application, `production` on the
production one.

- Secrets resolve from the picked group first, then from **`default`**, which every application shares. Put what all
  applications use (SMTP, registry credentials) in `default`, and what differs per environment in the environment's
  group. When both hold a name, the picked group wins. Leave the picker on `default` when the application has no
  values of its own.
- Applications saved earlier with several groups (or without `default` first) keep their ordered list, where the last
  group in the list wins; move groups up or down to change it.
- **Insert secret** lists only the secrets the attached groups provide. Saving fails when the values reference a name
  none of them holds.
- A group can be limited to where it may be used (**Edit → Where it can be used**: a cluster and a namespace pattern
  such as `*-prd`). An application outside those scopes cannot attach it, so a dev application cannot read production
  values.
- Changing a value, or the picked group, shows "secrets changed": **Plan** then **Apply** to deploy.

## Uninstall

**Uninstall** deletes every object the application created. The namespace stays (TimeOps never deletes namespaces):
delete it yourself when it is empty and no longer needed.

## Conflicts with another application

Every object TimeOps creates carries the label `timeops.io/app: <application id>`. An object labelled for **another**
application is always a conflict, adopt or not: two applications must never manage the same object. The failed run
says which case it is:

- **"belongs to application X"**: X exists in this workspace. Uninstall X (or **Forget** it, which keeps its objects
  but leaves their label), or give your new application another name so its objects do not collide.
- **"carries the label of an application that no longer exists"**: the owner is gone from this workspace. This happens
  after the TimeOps database was reset or restored, after **Forget**, or when the same cluster is also connected to
  another workspace (then the owner may still be alive there: check before changing anything).

To take such objects over, remove the old label, then apply with **Adopt existing objects** on:

```bash
OLD=<the old application id, shown on each conflict row>
NS=<the namespace>

# What carries the old label (namespaced and cluster-wide objects)
kubectl get all,cm,secret,sa,role,rolebinding -n $NS -l timeops.io/app=$OLD
kubectl get crd,clusterrole,clusterrolebinding,mutatingwebhookconfiguration,validatingwebhookconfiguration -l timeops.io/app=$OLD

# Remove the label: nothing is deleted
for k in deploy statefulset daemonset svc cm secret sa role rolebinding; do kubectl -n $NS label $k -l timeops.io/app=$OLD timeops.io/app-; done
for k in crd clusterrole clusterrolebinding mutatingwebhookconfiguration validatingwebhookconfiguration; do kubectl label $k -l timeops.io/app=$OLD timeops.io/app-; done
```

> **Never delete a CustomResourceDefinition that still has resources.** Deleting a CRD deletes every resource of its
> kind: for CloudNativePG, every PostgreSQL `Cluster` and its data. Remove the label instead. Check first, for example
> `kubectl get clusters.postgresql.cnpg.io -A`.

**Use the same application name as before.** For a Helm chart the application name is the release name, and charts
name their objects after it. With another name, the new release creates a second set of objects (for an operator: a
second operator running next to the old one) and the old set stays behind. Either reuse the old name, or delete the old
set yourself (`kubectl delete … -l timeops.io/app=$OLD`, CRDs excepted) before applying.

## When something fails

| Symptom                                                                                              | Likely cause                                                                                                                                                                                           |
| ---------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Plan or Apply refused: cluster busy                                                                  | Another application run (or provisioning) is active on that cluster. Wait for it to finish.                                                                                                            |
| Render fails: chart or version not found                                                             | Wrong repository URL, chart name or version. Check them with the commands in the source's guide.                                                                                                       |
| Render fails: `unauthorized` / `401` / `403`                                                         | The repository or registry is private. Private sources are not supported yet.                                                                                                                          |
| Render fails: `helm` not found                                                                       | The TimeOps server has no `helm` command. Ask your administrator.                                                                                                                                      |
| Saving fails: variable group not allowed                                                               | The group's scopes do not include this cluster / namespace. Attach another group, or widen the group's scopes on **Configuration → Variable groups**.                                                                 |
| Plan fails: the rendered manifests reference a secret that is not in the application's variable groups | The chart itself references that name. Create the secret in an attached group, or attach the group that holds it.                                                                                      |
| Plan fails: secrets referenced outside a Secret                                                      | The chart puts `${{ secrets.… }}` in a Deployment or a ConfigMap. Move it into a Secret, or set the value in the application's values instead.                                                         |
| Plan shows `conflict`                                                                                | An object with the same name exists. No owner: remove it, or turn on **Adopt existing objects**. Another application's: see [Conflicts with another application](#conflicts-with-another-application). |
| Apply fails at Wait for health                                                                       | Pods do not start in time. Open the cluster's **Pods** page: status, events and logs show why (wrong image, missing secret, not enough resources).                                                     |
