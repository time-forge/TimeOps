# Walkthrough: cert-manager

Install **cert-manager** once per cluster: it creates and renews TLS certificates as Kubernetes objects
(`Certificate`, `Issuer`, `ClusterIssuer`), and other software asks it for theirs. Tested on k3s with chart
`v1.21.3` (2026-12-02, a new cluster).

> **Used by** [PostgreSQL backups to ObjectStore](postgres-cnpg-backup.md) (the Barman Cloud Plugin's certificates),
> [MongoDB with a web UI (OpenEverest)](mongodb-openeverest.md) (OLM's package server) and, later, Let's Encrypt
> certificates for Ingresses.

## 1. Check whether it is there

cert-manager runs once per cluster; installing it twice breaks both. Skip this page when the cluster already has it:
cluster → **Workloads → Deployments**, namespace `cert-manager` (`cert-manager`, `cert-manager-cainjector`,
`cert-manager-webhook`). With kubectl:

```bash
kubectl get crd certificates.cert-manager.io
```

## 2. Install it

**Applications → New application** (or **Charts** → repository **cert-manager (jetstack)**):

| Field | Value |
|---|---|
| Cluster | your cluster |
| Name | `cert-manager` |
| Namespace | `cert-manager` |
| Source | **Helm repository** |
| Repository URL | `https://charts.jetstack.io` |
| Chart | `cert-manager` |
| Version | `v1.21.3` (pin it; with the `v`) |

Values:

```yaml
crds:
  enabled: true   # install cert-manager's CRDs (Certificate, Issuer, …) with the chart
```

**Create application** → **Plan** → **Apply**. It installs 6 CRDs, three Deployments (`cert-manager`,
`cert-manager-cainjector`, `cert-manager-webhook`) and their RBAC and webhooks. A post-install job,
`cert-manager-startupapicheck`, waits until cert-manager answers. When the application is healthy, cert-manager is
ready.

## 3. Check

```bash
kubectl -n cert-manager get pods
# NAME                                       READY   STATUS    RESTARTS   AGE
# cert-manager-bc8ddc9f6-szrff               1/1     Running   0          97s
# cert-manager-cainjector-557444dc8d-qrcv4   1/1     Running   0          98s
# cert-manager-webhook-bf7f8b575-qrn5w       1/1     Running   0          97s
```

Three pods `Running`. The post-install job `cert-manager-startupapicheck` is gone once it succeeded: the chart asks
for that (`helm.sh/hook-delete-policy: hook-succeeded`), as with Helm. Its result is in the run log.

```bash
kubectl get certificates -A
```

`No resources found` on a new cluster: nothing has asked for a certificate yet. Once other software uses cert-manager,
its certificates are listed here with `READY True`.

A `Certificate` that stays `READY False`: `kubectl describe certificate <name> -n <namespace>` names the reason, and
the `cert-manager` pod's log has the details.

## Good to know

- **Resources.** Three small pods, a few tens of MB of memory each.
- **Uninstalling** removes the Deployments; the CRDs stay (TimeOps never prunes CRDs) and so do the certificates'
  Secrets. Software that relies on cert-manager stops getting renewals: uninstall it only when nothing uses it.
- **Upgrading.** Change the chart version and read cert-manager's release notes first; upgrade one minor version at a
  time.
- **Let's Encrypt.** Add a `ClusterIssuer` (ACME, HTTP-01 through the ingress controller or DNS-01) and annotate an
  Ingress with `cert-manager.io/cluster-issuer`; cert-manager then fills the Ingress's TLS Secret.

## When something fails

| Symptom | Likely cause |
|---|---|
| Plan of another application fails: `the cluster does not serve cert-manager.io/v1 Certificate` | cert-manager is not installed (step 2) |
| The apply waits on `cert-manager-startupapicheck`, then fails | The webhook is not reachable yet: look at the `cert-manager-webhook` pod; apply again once it runs |
| Plan shows conflicts on cert-manager CRDs | cert-manager is already installed another way (step 1): use that one |
