# TimeOps user guide

How to use TimeOps from the web UI. These pages are for people who deploy and run things with TimeOps, not for
developers of TimeOps (see `docs/` and `AGENTS.md` for that).

## Applications

An **application** is something TimeOps installs into one namespace of a cluster: a Helm chart or plain Kubernetes
YAML, with your values.

- [Applications: how they work](applications/README.md): create, plan, apply, update, uninstall
- [From a Helm repository](applications/helm-repository.md): charts served over HTTPS (`index.yaml`)
- [From an OCI registry](applications/oci-registry.md): charts stored in a container registry (`oci://`)
