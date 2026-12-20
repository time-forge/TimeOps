# Applications from a Git repository

Deploy a Helm chart or plain Kubernetes manifests straight from a Git repository (GitHub, GitLab, Bitbucket, Azure
DevOps, Gitea, any Git server over HTTPS), public or private. TimeOps fetches the repository on every run and records
the exact commit it deployed.

## Before you start

1. **Connect the repository** once: **Delivery → Repositories** ([repositories.md](../repositories.md)). Private
   repositories need a read-only token; **Test connection** must say *Connected*.
2. Know the **path** of the chart or manifests in the repository, e.g. `apps/web`.

## Create the application

**Applications → New application**, **Source: Git repository**:

| Field | Value |
|---|---|
| Repository | the connected repository |
| Path | the directory holding `Chart.yaml` (Helm) or `*.yaml` / `*.yml` files (plain manifests). Empty = the repository root |
| Revision | a branch (`main`), a tag (`v1.4.0`) or a full commit SHA. Empty = the default branch (`HEAD`) |
| Value files | Helm only, optional: files relative to the path (`values-prod.yaml`), one per line, applied in order |
| Values | your overrides, applied **after** the value files (they win). Use `${{ secrets.NAME }}` for passwords |

What TimeOps finds in the path:

| Path holds | Deployed as |
|---|---|
| `Chart.yaml` | a Helm chart (`helm template`), with its value files then your values |
| `*.yaml` / `*.yml` files (no `Chart.yaml`) | plain manifests, in file name order; sub-directories are not read |
| `kustomization.yaml` | not supported yet: the run fails with a message |

## Plan and apply

**Plan** and **Apply** work as for any application. Runs of a Git application have one more step, **Fetch source**:

```
Repository gitops (https://github.com/org/gitops), path apps/web
Revision main → 1a2b3c4 (refs/heads/main)
Commit 1a2b3c4 by Jane: Bump image to 1.4 (12 files)
Helm chart with 1 value file(s)
```

The run page shows the commit (short SHA, branch, message). To deploy a newer commit, push it, then **Plan** /
**Apply** again: TimeOps does not watch the repository yet (no webhooks or polling).

## Roll back

On an older run, **Run again** deploys **that commit**, even if the branch moved since. To stay on a version, put a
tag or a commit SHA in **Revision**.

## Secrets

- Your **Values** in TimeOps: `${{ secrets.NAME }}` anywhere, as for other sources.
- Inside the repository (the chart's `values.yaml`, value files, templates, manifests): `${{ secrets.NAME }}` is
  resolved **only in a `kind: Secret`** (`stringData`, or `data` with `b64enc`). Anywhere else the run fails, so a
  placeholder never reaches a pod as a password. The repository never holds the values.
- Attach the variable groups holding those names to the application.

## Good to know

- **Chart dependencies** (`dependencies:` in `Chart.yaml`) must be vendored: run `helm dependency build` and commit
  the `charts/` directory. TimeOps does not download dependencies yet.
- A repository used by an application cannot be deleted: change or delete the application first.
- The token of a private repository is used only to fetch; TimeOps never pushes.
- Example: [n8n from a private GitHub repository](../walkthroughs/n8n-from-git.md).
