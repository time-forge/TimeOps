# Application from an OCI registry

Use this when the chart's documentation installs it with an `oci://` address (`helm install … oci://…`). The chart is
stored in a container registry (Docker Hub, GitHub Container Registry, Harbor, …) like an image.

General steps (plan, apply, values, secrets, uninstall): [README.md](README.md).

## Fields

| Field | What to enter | Example |
|---|---|---|
| Source | **OCI registry** | |
| OCI reference | The `oci://` address. Either the full chart address, or the address of its folder | `oci://ghcr.io/stefanprodan/charts/podinfo` |
| Chart | Empty when the reference is the full address; otherwise the chart's name, added to the end | *(empty)* |
| Version | An exact chart version (the tag in the registry, not `latest`) | `6.17.0` |
| Values | Optional YAML overriding the chart's defaults, exactly as for a Helm repository | see below |

These two forms deploy the same chart:

| OCI reference | Chart |
|---|---|
| `oci://ghcr.io/stefanprodan/charts/podinfo` | *(empty)* |
| `oci://ghcr.io/stefanprodan/charts` | `podinfo` |

The reference must start with `oci://`; the form refuses anything else.

## Example: podinfo

The same podinfo chart is published as an OCI artifact on GitHub Container Registry (public, no login).

1. **Applications → New application**.
2. Fill in:

   | Field | Value |
   |---|---|
   | Cluster | your cluster |
   | Name | `podinfo-oci` |
   | Namespace | `podinfo-oci` |
   | Source | OCI registry |
   | OCI reference | `oci://ghcr.io/stefanprodan/charts/podinfo` |
   | Chart | *(empty)* |
   | Version | `6.17.0` |

   Values:

   ```yaml
   replicaCount: 2
   ui:
     message: "Hello from OCI"
   ```

3. **Create application**, then **Plan**. The run lists a Deployment and a Service as `create`.
4. **Apply**. The run ends successfully once both pods are ready.
5. Check it: in the cluster, open **Pods** with namespace `podinfo-oci`. Open **Shell** on a pod and run
   `wget -qO- localhost:9898`: the answer contains `"message": "Hello from OCI"`.

## Find the right values

- Chart information and its default values:

  ```bash
  helm show chart  oci://ghcr.io/stefanprodan/charts/podinfo --version 6.17.0
  helm show values oci://ghcr.io/stefanprodan/charts/podinfo --version 6.17.0
  ```

- Available versions: the registry's web page lists the tags (for GHCR: the package page on GitHub).

- What TimeOps will deploy, rendered on your machine the same way:

  ```bash
  helm template podinfo oci://ghcr.io/stefanprodan/charts/podinfo --version 6.17.0 -n podinfo-oci -f my-values.yaml
  ```

## Good to know

- A wrong version fails at the **Render** step ("not found"): check the tag in the registry.
- Registries that need a login (private charts) are not supported yet; they fail at **Render** with `unauthorized`.
- Like Helm repository charts, OCI charts are rendered with `helm template` and applied by TimeOps (no `helm install`).
