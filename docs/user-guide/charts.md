# Browse Helm charts

**Charts** (menu *Applications → Charts*) lists the charts of a public Helm repository, like `helm search repo`, and
opens a chart's README and default values for any version. From there, **Create application** opens the application
form with the repository, chart and version filled in.

## Pick a repository

Click the repository box. It offers:

- the repositories your applications already install from, with how many applications use each;
- a few well-maintained repositories: CloudNativePG, Percona, cert-manager (jetstack), ingress-nginx,
  prometheus-community, Grafana, Argo, Longhorn, Cloudflare (Cloudflare Tunnel).

Or type any repository URL (the address that serves `index.yaml`, for example `https://charts.jetstack.io`) and press
**Enter** or **Load**. Nothing is saved: the page reads the repository each time you open it.

> The Bitnami repository is not suggested: since August 2025 its free images are frozen and get no security fixes.

## The list

Each row shows the chart's name, description, **newest stable version**, its app version and how many versions the
repository has. Type in the search box to filter by name or description. A **deprecated** badge means the maintainers
retired the chart.

The line under the box says when TimeOps last read the repository. TimeOps keeps a copy for 5 minutes; the refresh
button reads it again at once (useful right after a release).

## A chart

Click a row:

- **Version**: every published version, newest first; pre-releases (`-rc`, `-beta`) and deprecated versions are marked.
  The page opens on the newest stable one.
- **README** and **Default values**: from the chart archive of the chosen version. Use the values tab to see what you
  can change before you write your application's values.
- **Create application**: the new-application form opens with this repository, chart and version. Pick the cluster and
  namespace, add values if needed, then plan and apply as usual
  ([Applications: how they work](applications/README.md)).

## Limits

- Public repositories over HTTP(S) only. Private repositories, OCI registries (`oci://`) and searching Artifact Hub
  come later; for an OCI chart, create the application directly ([From an OCI registry](applications/oci-registry.md)).
- Very large repositories (an `index.yaml` over 64 MiB, a chart archive over 20 MiB) are refused.
- If a repository cannot be read, the message names the host and what it answered. Check the URL in a browser: adding
  `/index.yaml` to it should download a file.
