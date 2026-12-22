# TimeOps user guide

How to use TimeOps from the web UI. These pages are for people who deploy and run things with TimeOps, not for
developers of TimeOps (see the [developer guide](../developer-guide/README.md) for that).

## Server

- [Install](server/install.md): the install script, first admin, master key, uninstall
- [Update](server/update.md): run the script again; go back to the previous version
- [Run TimeOps securely](server/hardening.md): the checklist after the install (HTTPS, port 8080, two-factor, MCP, backups) and the ways back in when locked out
- [Troubleshooting](server/troubleshooting.md): a server with only IPv6, port 8080 taken, ports 80 / 443 taken by an old proxy

## Servers

- [Requirements](servers.md): what a server TimeOps manages needs (Linux, OpenSSH 7.4+, keys); old servers that fail to connect

## Files

- [Files on a server](files.md): browse, upload, download, rename, delete over SFTP; "Permission denied"

## Applications

An **application** is something TimeOps installs into one namespace of a cluster: a Helm chart or plain Kubernetes
YAML, with your values.

- [Applications: how they work](applications/README.md): create, plan, apply, update, uninstall
- [From a Helm repository](applications/helm-repository.md): charts served over HTTPS (`index.yaml`)
- [From an OCI registry](applications/oci-registry.md): charts stored in a container registry (`oci://`)
- [Browse Helm charts](charts.md): a repository's charts, versions, README and default values; create an application from one
- [Environments](environments.md): dev, staging, production; protection, placement rules, secrets per environment
- [Variables](variables.md): configuration that is not secret, shared by applications, with a value per environment
- [Docker apps](docker-apps.md): a Docker Compose file deployed to a server running Docker, without Kubernetes

## Credentials, repositories and builds

- [Credentials](credentials.md): SSH keys, usernames and passwords, tokens; saved once, picked by servers and repositories
- [Git repositories](repositories.md): connect GitHub, GitLab, Bitbucket, Azure DevOps or any Git server; tokens per host
- [Builds](builds.md): build a Docker image from a repository's Dockerfile on a Docker host, follow the log, rebuild
- [Pipelines](pipelines.md): build several images under one version tag and deploy them with one click

## Settings

- [Workspaces](workspaces.md): switch workspace, links to a workspace, create and delete one
- [Navigation](navigation.md): show Docker menus, Kubernetes menus or both, for the whole workspace
- [Security rules](security-rules.md): let in only your office and VPN, block an address, limit how many requests one client may send; try a rule with Log only first

## Sign-in

- [Users](users.md): add people, with a password and a role; add roles and choose what they may do
- [Access tokens](access-tokens.md): connect Claude Code, claude.ai connectors and other AI agents (MCP) as you, per workspace and scope
- [Change your password](change-password.md): while signed in, from the account menu
- [Two-factor authentication](two-factor.md): a code from your phone at sign-in; new or lost phone; require it
- [Reset a password](reset-password.md): a forgotten password or a locked-out admin, on the machine, Docker or Kubernetes
- [Locked out by a security rule](security-rules-lockout.md): TimeOps answers "does not accept this request from your network" or "Too many requests"

## Back up

- [Back up the TimeOps database](backup.md): SQLite (`VACUUM INTO`, never `cp`) or PostgreSQL (`pg_dump`) while TimeOps runs; encrypt it (it holds the key ring); restore on the machine, Docker or Kubernetes

## Observe

- [Monitoring](monitoring.md): servers, clusters and applications now; what needs attention; metrics and logs of your apps with Prometheus, Grafana, Loki and Alloy
- [Audit log](audit-log.md): who changed what and when; filters, details, trace ids

## Walkthroughs

- [cert-manager](walkthroughs/cert-manager.md): once per cluster, from its Helm repository; TLS certificates for other software (backup plugins, OpenEverest, Ingresses)
- [PostgreSQL with CloudNativePG](walkthroughs/postgres-cnpg.md): operator from its Helm repository → database as Plain YAML → connect (TimeOps shell, port forward, DBeaver notes)
- [A bucket and a key for backups](walkthroughs/s3-bucket.md): what the backup walkthroughs need from your S3-compatible storage: a bucket, a key limited to it, the right endpoint; check the key; limits behind Cloudflare
- [PostgreSQL backups to S3 storage](walkthroughs/postgres-cnpg-backup.md): cert-manager → Barman Cloud Plugin → bucket with a key limited to it → a `postgres-backup` application (`ObjectStore`, nightly `ScheduledBackup`) + one `plugins` block in the `Cluster` → test restore next to the database → point-in-time restore in place
- [MongoDB with the Percona Operator](walkthroughs/mongodb-psmdb.md): operator from its Helm repository (all namespaces) → database as Plain YAML with an application user → connect (TimeOps shell, port forward) → production checklist
- [MongoDB backups to S3 storage](walkthroughs/mongodb-psmdb-backup.md): bucket with a key limited to it → the key as a `mongo-backup` application → one `backup` block in the `PerconaServerMongoDB` (nightly logical backups, oplog for point-in-time) → test restore into a second database → restore in place
- [Databases with a web UI (OpenEverest)](walkthroughs/openeverest.md): OpenEverest from its Helm repository (MongoDB and PostgreSQL) → sign in → backup storage (S3) → create databases, back up, restore to a point in time from its UI
- [n8n from a private GitHub repository](walkthroughs/n8n-from-git.md): GitHub token → connect → test → prepare the chart (deploy from Git: next release)
- [Cloudflare Tunnel](walkthroughs/cloudflare-tunnel.md): which chart → token as a secret → cloudflared from the chart or as Plain YAML (node placement) → wildcard hostnames through Traefik → move from a hand-applied cloudflared
- [Back up TimeOps to S3 storage](walkthroughs/timeops-backup-s3.md): write-only bucket key → age key pair → nightly CronJob (consistent copy, encrypted, uploaded in the cluster or off-site) → restore
