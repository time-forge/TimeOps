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

**Applications → New application**, then fill in:

| Field                    | Meaning                                                                                                                                                                                 |
| ------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Cluster                  | Where it is installed (with its Kubernetes version). Chosen for you when the workspace has one. Cannot change later.                                                                    |
| Name                     | Up to 53 characters. Labels every object the application owns. Filled from the chart name when empty. Cannot change later.                                                              |
| Namespace                | Pick one of the cluster's namespaces, or type a new name (**Create …**): it is created on the first apply. Up to 63 characters. Cannot change later.                                    |
| Source                   | Helm repository, OCI registry, Plain YAML or Git repository (see the guides).                                                                                                                           |
| Values                   | Your chart values in YAML. Optional: empty = the chart's defaults.                                                                                                                      |
| Adopt existing objects   | Off by default. Turn it on to take over objects that already exist and no application manages (for example something installed earlier with `helm install`).                            |
| Overwrite secrets        | Off by default. When off, keys that already exist in a Secret keep their value in the cluster (generated passwords survive a redeploy). Turn it on to write the chart's values instead. |
| Health timeout (seconds) | How long an apply waits for the objects to become healthy (default 300, 30–3600).                                                                                                       |

**Create application** only saves it. Nothing is deployed yet. **Create & plan** saves it and starts a Plan right away (still nothing deployed: Plan only shows what Apply would change).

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

## The application page

- **Status** (three columns): **App health** (the worst health of the application's objects, read live: Healthy,
  Progressing, Degraded, Missing…), **Sync status** (Synced to revision N, or OutOfSync when the source, values,
  groups or secrets changed and are not applied yet) and **Last sync** (the last apply run).
- **Topology** shows the objects as a graph: the application, its objects (Deployment, Service, ConfigMap…) and what
  the cluster created from them (ReplicaSets, Pods, EndpointSlices). **Tree view** shows the same as a list. The filter
  next to the name dims what does not match; **-** / **+** on a card hides or shows its children.
- In the graph: scroll to move, **Ctrl** (or **Cmd**) + scroll or a trackpad pinch to zoom, drag a card to move it.
  **ELK Layout** arranges every card again (and undoes your moves); the **%** button fits the whole graph on screen.
- **Click a card** for its details: health and why, ready / restarts / images, labels, events, and the actions of the
  cluster pages: **View manifest**, **Logs** and **Shell** (pods), **Restart** and **Scale** (workloads), **Delete**.
  The ⋮ menu of a card has the same actions.
- The page refreshes every 5 seconds; **Refresh** reloads now or turns **Live** off.

## Go back to an earlier version

**History and rollback** lists every run. **Rollback** on an earlier successful apply deploys that run's source,
version, values and secret groups again (secrets take their current values). The application's saved source does not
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
  a Secret and read it with `secretKeyRef`.
- To keep the text `${{ … }}` as it is, write `$${{ … }}`.

### One chart, several environments: secret groups

Secrets live in **groups**. Every workspace has a `default` group; create more on **Secrets → Groups**, typically one
per environment, and give each the **same secret names** with different values:

| Group | `DB_PASSWORD` |
|---|---|
| `dev` | the dev password |
| `production` | the production password |

On the application, **Secret groups** lists the groups it uses. The values stay identical in every environment
(`${{ secrets.DB_PASSWORD }}`); only the attached group changes: `dev` on the dev application, `production` on the
production one.

- You can attach several groups, e.g. `shared` (SMTP, registry credentials) then `production`. When two attached groups
  hold the same name, **the last one in the list wins**; move groups up or down to change it.
- **Insert secret** lists only the secrets the attached groups provide. Saving fails when the values reference a name
  none of them holds.
- A group can be limited to where it may be used (**Edit → Where it can be used**: a cluster and a namespace pattern
  such as `*-prd`). An application outside those scopes cannot attach it, so a dev application cannot read production
  values.
- Changing a value, or the attached groups or their order, shows "secrets changed": **Plan** then **Apply** to deploy.

## Uninstall

**Uninstall** deletes every object the application created. The namespace stays (TimeOps never deletes namespaces):
delete it yourself when it is empty and no longer needed.

## When something fails

| Symptom                                      | Likely cause                                                                                                                                       |
| -------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| Plan or Apply refused: cluster busy          | Another application run (or provisioning) is active on that cluster. Wait for it to finish.                                                        |
| Render fails: chart or version not found     | Wrong repository URL, chart name or version. Check them with the commands in the source's guide.                                                   |
| Render fails: `unauthorized` / `401` / `403` | The repository or registry is private. Private sources are not supported yet.                                                                      |
| Render fails: `helm` not found               | The TimeOps server has no `helm` command. Ask your administrator.                                                                                  |
| Saving fails: secret group not allowed | The group's scopes do not include this cluster / namespace. Attach another group, or widen the group's scopes on **Secrets → Groups**. |
| Plan fails: the rendered manifests reference a secret that is not in the application's secret groups | The chart itself references that name. Create the secret in an attached group, or attach the group that holds it. |
| Plan fails: secrets referenced outside a Secret | The chart puts `${{ secrets.… }}` in a Deployment or a ConfigMap. Move it into a Secret, or set the value in the application's values instead. |
| Plan shows `conflict`                        | An object with the same name exists and no application owns it. Remove it, or turn on **Adopt existing objects**.                                  |
| Apply fails at Wait for health               | Pods do not start in time. Open the cluster's **Pods** page: status, events and logs show why (wrong image, missing secret, not enough resources). |
