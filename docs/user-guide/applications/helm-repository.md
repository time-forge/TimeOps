# Application from a Helm repository

Use this when the chart's documentation says `helm repo add <name> https://…`. The repository is a website that
serves an `index.yaml` listing its charts and versions.

General steps (plan, apply, values, secrets, uninstall): [README.md](README.md).

## Fields

| Field | What to enter | Example |
|---|---|---|
| Source | **Helm repository** | |
| Repository URL | The URL from `helm repo add` (not the chart's web page) | `https://stefanprodan.github.io/podinfo` |
| Chart | The chart's name in that repository | `podinfo` |
| Version | An exact chart version (not the app version, not `latest`) | `6.17.0` |
| Values | Optional YAML overriding the chart's defaults | see below |

## Example: podinfo

[podinfo](https://github.com/stefanprodan/podinfo) is a small web app (one Deployment, one Service): a good first
application to check that a cluster deploys.

1. **Applications → New application**.
2. Fill in:

   | Field | Value |
   |---|---|
   | Cluster | your cluster |
   | Name | `podinfo` |
   | Namespace | `podinfo-test` |
   | Source | Helm repository |
   | Repository URL | `https://stefanprodan.github.io/podinfo` |
   | Chart | `podinfo` |
   | Version | `6.17.0` |

   Values:

   ```yaml
   replicaCount: 2
   ui:
     message: "Hello from TimeOps"
   ```

3. **Create application**, then **Plan**. The run lists a Deployment and a Service as `create`.
4. **Apply**. The run ends successfully once both pods are ready.
5. Check it: in the cluster, open **Pods** with namespace `podinfo-test`. Two pods run, with an `app` badge. Open
   **Shell** on one and run `wget -qO- localhost:9898`: the answer contains `"message": "Hello from TimeOps"`.

Try a change: set `replicaCount: 3`, **Save**, **Plan** (the Deployment shows `update`), **Apply**.

## Find the right values

- Versions of a chart:

  ```bash
  helm search repo podinfo/podinfo --versions   # after: helm repo add podinfo https://stefanprodan.github.io/podinfo
  ```

- Its default values (copy the parts you want to change into **Values**):

  ```bash
  helm show values podinfo --repo https://stefanprodan.github.io/podinfo --version 6.17.0
  ```

- What TimeOps will deploy, rendered on your machine the same way:

  ```bash
  helm template podinfo podinfo --repo https://stefanprodan.github.io/podinfo --version 6.17.0 \
    -n podinfo-test -f my-values.yaml
  ```

## Good to know

- TimeOps renders the chart with `helm template` and applies the result itself; it does not run `helm install`. The
  release does not appear in `helm ls`, and chart functions that read the cluster (`lookup`) return nothing.
  A chart that generates a certificate itself (`genCA`) and uses `lookup` to keep it therefore makes a new one on every
  apply: the Secret is kept from the cluster, but a webhook's `caBundle` changes, and the webhook stops working. Plan
  shows it as `update … clientConfig.caBundle` on every apply. Give such charts a fixed certificate through their
  values (most have one, e.g. `webhook.certs`), the key as `${{ secrets.NAME }}`.
- Chart hooks (`helm.sh/hook`) run as with Helm: `pre-install` / `post-install` on the first apply, `pre-upgrade` /
  `post-upgrade` on later ones (the run log says which). Test, delete and rollback hooks do not run; uninstall does
  not run `pre-delete` cleanup jobs yet. `helm.sh/hook-delete-policy` and `helm.sh/resource-policy: keep` are honored.
- Repositories that need a login are not supported yet.
