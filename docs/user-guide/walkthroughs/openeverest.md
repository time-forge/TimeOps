# Walkthrough: Databases with a web UI (OpenEverest)

Install **OpenEverest** (formerly Percona Everest) with TimeOps, then create MongoDB and PostgreSQL databases, schedule
backups, turn on point-in-time recovery and restore from its web UI. The examples use MongoDB; PostgreSQL works the
same way in the UI.

> **Status.** Chart `openeverest` `1.17.1` (OpenEverest 1.17.1, Percona Operator for MongoDB 1.23.1). **Step 1 tested**
> on k3s v1.37 (2026-12-02): one apply, about 2.5 minutes, the MongoDB operator `Succeeded`, the webhook certificate
> kept. Steps 2–6 tested with MongoDB 8.0 (2026-12-03): backups to a self-hosted S3-compatible storage in the same
> cluster, a database, a backup (`Succeeded` in seconds), a restore from it (about 30 seconds, later writes gone), PITR
> on (the oplog lands in `pbmPitr/` every 10 minutes). PostgreSQL 18 tested the same day: a database, its first backup
> (taken at creation), a manual backup and a restore. Not tested yet: a point-in-time restore. When you do, update this
> note and fix what differs.

> **Example values.** OpenEverest in namespace `everest-system`, databases in namespace `everest`, backups to
> the bucket `everest-backups` on your S3-compatible storage (endpoint `https://s3.example.com`, region `us-east-1`:
> replace both with yours).

## What gets installed

| Namespace | What |
|---|---|
| `everest-system` | The OpenEverest server (UI and API) and its operator |
| `everest-olm` | OLM, which installs and upgrades the database operators |
| `everest-monitoring` | VictoriaMetrics operator and kube-state-metrics (metrics shown in the UI) |
| `everest` | The database operators (Percona Operator for MongoDB, Percona Operator for PostgreSQL), and the databases you create |

The databases are created and changed in the OpenEverest UI, not as TimeOps applications: do not edit them from
TimeOps, or each side overwrites the other.

## Before you start

- **cert-manager** in the cluster ([cert-manager](cert-manager.md)). The values
  below let it issue the certificate of OLM's package server; without it, every apply from TimeOps would generate a new
  certificate that no longer matches the key kept in the cluster.
- **No other Percona operator for the same engine watching all namespaces** (MongoDB or PostgreSQL). OpenEverest
  installs its own in `everest`; a second one watching every namespace would manage the same databases. An operator
  installed with `watchAllNamespaces: true` must be narrowed to its own namespace first (its values:
  `watchAllNamespaces: false`, `watchNamespace: <namespace>`).

## 1. Install OpenEverest

### A certificate for the operator's webhook

The OpenEverest operator checks every database change through a webhook. Left alone, the chart makes a new
certificate for it on every apply from TimeOps, while the cluster keeps the first one: from the second apply on,
creating or changing a database fails with `x509: certificate signed by unknown authority`. Make one certificate,
valid 10 years, and give it to the chart. On any machine with `openssl`:

```bash
S=everest-operator-webhook-service; N=everest-system
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -keyout webhook.key -out webhook.crt \
  -subj "/CN=$S.$N.svc" -addext "subjectAltName=DNS:$S,DNS:$S.$N,DNS:$S.$N.svc"
echo; echo "== Values: tls.crt and ca.crt (the same line) =="; base64 < webhook.crt | tr -d '\n'; echo
echo; echo "== Workspace secret OPENEVEREST_WEBHOOK_TLS_KEY =="; base64 < webhook.key | tr -d '\n'; echo
```

The rows of `.` and `+` are `openssl` making the key. Each `==` heading names where its line goes.

- **Workspace secrets**: add `OPENEVEREST_WEBHOOK_TLS_KEY` with the key's line.
- Then delete `webhook.crt` / `webhook.key` from the machine. Nothing else depends on this certificate (no data is
  encrypted with it, nothing outside the cluster trusts it): the values and the workspace secret are all you need, on
  this cluster or another one. When lost, make a new one and apply.

### The application

**Applications → New application**:

| Field | Value |
|---|---|
| Cluster | your cluster |
| Name | `openeverest` |
| Namespace | `everest-system` |
| Source | **Helm repository** |
| Repository URL | `https://openeverest.github.io/helm-charts/` |
| Chart | `openeverest` |
| Version | `1.17.1` (pin it) |
| Advanced → Health timeout | `1800` (see below) |

Values:

```yaml
upgrade:
  preflightChecks: false       # see below
olm:
  packageserver:
    tls:
      type: cert-manager       # cert-manager issues the package server's certificate (see "Before you start")
dbNamespace:                   # one operator per database engine; MongoDB's (psmdb) is always installed
  pxc: false                   # MySQL (Percona XtraDB Cluster): remove the line to offer MySQL databases too
  # postgresql: false          # uncomment for MongoDB only (PostgreSQL is installed by default)
operator:
  webhook:
    certs:                     # the certificate made above; the same line twice (it is its own CA)
      tls.crt: <certificate line>
      ca.crt: <certificate line>
      tls.key: ${{ secrets.OPENEVEREST_WEBHOOK_TLS_KEY }}
```

Choose the engines before **Create & plan**: an operator's subscription, once created, is kept
(`helm.sh/resource-policy: keep`) even when you turn the engine off later (see "Good to know").

**Health timeout `1800`**: the apply waits for the chart's job `everest-operators-installer`, which waits up to 600
seconds for each of three steps per operator (OLM creates the install plan, the plan completes, the operator is
`Succeeded`). 1800 seconds lets the job reach its own limit before TimeOps stops waiting; usually it is done in a few
minutes, and later applies skip operators already installed. A run that times out does not stop the job: it continues
in the cluster.

`upgrade.preflightChecks: false` turns off the chart's `pre-upgrade` check job, which runs on every later apply (an
upgrade for TimeOps) and looks for an earlier OpenEverest under a name this version no longer uses. TimeOps versions
before the install / upgrade distinction ran it on the first apply too, where it failed with
`deployments.apps "percona-everest" not found`. Read the release notes before changing the chart version instead.

**Create & plan** → **Apply**. The plan creates about 120 objects in the namespaces above plus the
CRDs, then runs the chart's post-install jobs: one of them approves the operator installs that OLM prepares. Allow
several minutes: OLM downloads its catalog, then installs the operators in `everest` (one install plan for all of
them).

Ready when, in the cluster's pods:

| Namespace | Pod | |
|---|---|---|
| `everest-system` | `everest-server-…`, `everest-operator-…` | `Running` |
| `everest-olm` | `olm-operator-…`, `catalog-operator-…`, `packageserver-…` | `Running` |
| `everest` | `percona-server-mongodb-operator-…`, `percona-postgresql-operator-…` | `Running` |

```bash
kubectl -n everest get csv                # one ClusterServiceVersion per operator: PHASE Succeeded
kubectl -n everest get databaseengines    # psmdb and postgresql: installed
```

## 2. Sign in

The UI is the Service `everest` in `everest-system`, port 8080. To try it, forward it:

```bash
kubectl -n everest-system port-forward svc/everest 8080:8080
```

Open `http://127.0.0.1:8080`, user **`admin`**. The first password was generated at install:

```bash
kubectl -n everest-system get secret everest-accounts -o jsonpath='{.data.users\.yaml}' | base64 -d
```

The `passwordHash` under `admin` is the password itself (stored in plain text until you change it). Change it after
the first sign-in, and keep the new one in your password manager.

For daily use, publish the UI behind TLS: Cloudflare Tunnel to `http://everest.everest-system.svc.cluster.local:8080`
([Cloudflare Tunnel](cloudflare-tunnel.md)), or the chart's ingress values. Anyone who signs in can create and delete
databases: never expose it without TLS, and only to the people who run databases.

## 3. Backup storage

1. On your S3 storage: a bucket `everest-backups` and a key that can list, read, write and delete in it and nowhere
   else ([A bucket and a key for backups](s3-bucket.md)). The key goes into OpenEverest's form below; OpenEverest keeps
   it in the cluster, not in TimeOps.
2. OpenEverest → **Settings → Backup storages → Add backup storage**:

   | Field | Value |
   |---|---|
   | Name | `s3-backup` |
   | Namespace | `everest` |
   | Type | S3 compatible |
   | Bucket name | `everest-backups` |
   | Region | your storage's region (`us-east-1`) |
   | Endpoint | your storage's endpoint (`https://s3.example.com`). Storage in the same cluster: its Service, `http://<service>.<namespace>.svc.cluster.local:<port>`, not its public domain. A hostname behind Cloudflare is refused ([why](s3-bucket.md#behind-cloudflare)) |
   | Access key / Secret key | the key of point 1 |
   | Verify TLS certificate | **on** for an `https://` endpoint; off for plain HTTP inside the cluster (the warning the form then shows is about HTTPS endpoints) |
   | Force path-style URL access | **on** for self-hosted storage, which rarely has bucket subdomains |

   **Edit** on a backup storage shows the access and secret key empty: type both again before saving.

## 4. Create a database

**Databases → Create database → MongoDB** (or **PostgreSQL**):

| Step | Value |
|---|---|
| Basic information | Namespace `everest`, a name (`mongo-ui`), the newest version, the default storage class |
| Resources | 1 node to start (3, on 3 nodes, for production), a size preset |
| Scheduled backups | Backup type **Logical**, storage `s3-backup`, a daily schedule (the time is your local time), **retention 7** (`0` keeps every copy forever); **PITR on** |
| Monitoring | Leave off: it needs a PMM server ("monitoring endpoint"); backups and PITR work without it |

PostgreSQL adds **PG Bouncer** (a connection pooler between the applications and PostgreSQL; the connection details
point to it). Give it **Custom, 0.2 CPU** and the small memory preset: with "Sync requests with limits" on, every pod
reserves its limit, and the preset's 1 CPU for a pooler can leave the database `Pending` on a small node. A
PostgreSQL database also runs a `repo-host` pod (pgBackRest), and takes its first full backup as soon as it is
created.
| Advanced | Exposure: internal (ClusterIP) |

Create, and wait for **Up**.

## 5. Connect

The database page shows the **connection details**: host (`mongo-ui-rs0.everest.svc.cluster.local:27017` style),
user and password of the database's administrative user. Use them to create a user per application rather than
giving applications the administrator; in a shell on the database pod:

```bash
mongosh "mongodb://<admin user>@127.0.0.1:27017/admin"
```

```js
db.getSiblingDB("yourdb").createUser({ user: "yourapp", pwd: passwordPrompt(), roles: [{ role: "readWrite", db: "yourdb" }] })
```

The application's connection string, kept as a TimeOps workspace secret for that application:

```
mongodb://yourapp:<password>@mongo-ui-rs0.everest.svc.cluster.local:27017/yourdb?replicaSet=rs0&authSource=yourdb
```

PostgreSQL: the host is PG Bouncer's Service (`<database>-pgbouncer.everest.svc:5432`), the administrative user
`postgres`. For a shell, open the pod `<database>-instance1-…`, container **`database`** (the other containers have no
`psql`), and run `psql`: inside the pod it signs in as `postgres` without a password. Create a role and a database per
application (`CREATE ROLE yourapp LOGIN PASSWORD '…'; CREATE DATABASE yourdb OWNER yourapp;`), and connect with
`postgresql://yourapp:<password>@<database>-pgbouncer.everest.svc:5432/yourdb`. In `psql`, `\c <database>` takes the
rest of the line as its arguments: run it on a line of its own.

OpenEverest does not manage these users: the password lives where you keep it. Do not change the passwords of the
users OpenEverest set up itself (administrator, operator, monitor, backup).

## 6. Backups and restores

- **Backup now**: the database → **Backups → Create backup**. Its status reaches **Succeeded**; the bucket gets a
  folder per backup.
- **PITR**: the database's **Overview → Backups & PITR → Point-in-time Recovery → Edit → Enable PITR** (it uses the
  storage of the first schedule). Turning it on takes a full backup, then the oplog lands in the bucket under
  `<database>/<id>/pbmPitr/` every 10 minutes; the latest restorable time moves forward with it.
- **Restore**: the database → **Actions → Restore from a backup** → from a backup, or from a point in time. This
  replaces the database's data. After a point-in-time restore, take a new full backup: PITR continues from it.
  - **PostgreSQL** stops the database, restores its files (pgBackRest), and starts it again on a new timeline: the
    pod is created again, and connections drop until it is up. Applications that reconnect are fine.
  - **MongoDB** (logical backups) writes the data back into the running database: no new pod.
- **A new database from a backup**: **Create database from a backup** builds a second database, for a test restore.

Test one restore before you rely on it.

## Good to know

- **Passwords.** OpenEverest generates the databases' passwords and keeps them in the cluster. Copy one into a TimeOps
  workspace secret when an application needs it, and into your password manager.
- **Uninstalling.** Delete the databases in the UI first: uninstalling `openeverest` from TimeOps does not run the
  chart's pre-delete cleanup hooks. TimeOps never deletes namespaces or CRDs; delete the `everest*` namespaces by
  hand once nothing in them is needed. Backups stay in the bucket.
- **Database engines.** Choose them before the first apply. OpenEverest installs every engine by default and does
  not support removing one later ([Manage namespaces](https://openeverest.io/docs/current/administer/manage_namespaces/));
  adding one later is supported. Further database namespaces (per environment, for example) come from the chart
  `everest-db-namespace`, installed in each namespace
  ([Multiple namespaces](https://openeverest.io/docs/current/use/multi-namespaces/)).
- **Upgrading.** Read the OpenEverest release notes first; the chart refuses an upgrade until its CRDs are upgraded
  (its own check), and OLM upgrades the database operators.

## Remove OpenEverest completely

To start again from step 1, or to remove it for good. This deletes every database in `everest`: back up first.

1. Delete the databases in the UI.
2. TimeOps: the application `openeverest` → **Uninstall**, then delete the application.
3. What TimeOps leaves (namespaces, CRDs, objects OLM created):

   ```bash
   kubectl delete apiservice v1.packages.operators.coreos.com --ignore-not-found
   kubectl delete mutatingwebhookconfiguration everest-operator-mutating-webhook-configuration --ignore-not-found
   kubectl delete validatingwebhookconfiguration everest-operator-validating-webhook-configuration --ignore-not-found
   kubectl delete namespace everest everest-system everest-olm everest-monitoring
   kubectl get crd -o name | grep -E 'everest\.percona\.com|operators\.coreos\.com|victoriametrics\.com'
   ```

   Delete the listed CRDs (`kubectl delete <name> …`). Also delete the CRDs OLM installed for the database operators
   (`kubectl get crd -o name | grep percona.com`: `psmdb.percona.com`, `pgv2.percona.com`, `pxc.percona.com`), **unless
   another Percona operator in the cluster uses them** (for example [MongoDB (Percona)](mongodb-psmdb.md)).
4. Check that nothing is left: `kubectl get clusterrole,clusterrolebinding -o name | grep -iE 'everest|olm'`, and
   delete what is listed.

A namespace that stays `Terminating` waits on an object with a finalizer whose operator is gone:
`kubectl get all,perconaservermongodbs -n everest` names it.

## OpenEverest's own documentation

This page installs OpenEverest as a TimeOps application; the project documents `helm install` from a terminal. For
the UI's features (databases, backups, users and roles, single sign-on) its documentation is the reference:

| Topic | Page |
|---|---|
| Install with Helm, values | https://openeverest.io/docs/current/install/install_everest_helm_charts/ |
| Supported operators and Kubernetes versions | https://openeverest.io/docs/current/install/supported_operators_k8s/ |
| Create a database | https://openeverest.io/docs/current/use/db_provision/ |
| Backup storage, backups, PITR | https://openeverest.io/docs/current/backups_and_restore/AboutBackups/ |
| Restore | https://openeverest.io/docs/current/backups_and_restore/RestoreBackup/ |
| Known limitations | https://openeverest.io/docs/current/reference/known_limitations/ |
| Uninstall | https://openeverest.io/docs/current/uninstall/uninstall_everest_helm/ |

## When something fails

| Symptom | Likely cause |
|---|---|
| Plan fails: `the cluster does not serve cert-manager.io/v1 Certificate` | cert-manager is not installed ([cert-manager](cert-manager.md)) |
| The apply fails on `everest-helm-pre-upgrade-hook`: `deployments.apps "percona-everest" not found` | `upgrade.preflightChecks: false` is missing from the values (step 1). Add it, delete the failed job (`kubectl -n everest-system delete job <name>`), apply again |
| The UI says "no database engines available"; `kubectl -n everest get databaseengines` shows `not installed`, `kubectl -n everest get subscription` shows nothing, and pods `everest-helm-pre-delete-…` are `Completed` in `everest` | Installed with a TimeOps version that applied `pre-delete` hooks as ordinary objects: the chart's cleanup jobs ran and removed the operator subscriptions. Apply again with a current TimeOps: the subscriptions are created again, the post-upgrade job approves them and the cleanup jobs are pruned |
| Creating or changing a database fails: `x509: certificate signed by unknown authority` (webhook `everest-operator-webhook-service`); Plan shows `update … clientConfig.caBundle` on every apply | `operator.webhook.certs` is missing from the values (step 1). Add it, delete the old certificate once (`kubectl -n everest-system delete secret webhook-server-cert`: it is kept from the cluster otherwise), apply, then `kubectl -n everest-system rollout restart deployment everest-operator` |
| `percona-postgresql-operator` (or `percona-xtradb-cluster-operator`) is installed although you set it to `false` | The line was added after the first apply; the subscription is kept. Remove it by hand: `kubectl -n everest delete subscription <name>` and its CSV (`kubectl -n everest get csv`) |
| `Job everest/everest-operators-installer: running after 300s` | The health timeout is too short for the first operator install. The job keeps running: follow it with `kubectl -n everest logs job/everest-operators-installer -f`. Once it is `Completed` the operator is installed; set the health timeout to `1800` (step 1) for later applies |
| The installer job never starts a pod; `kubectl -n everest describe job everest-operators-installer`: `serviceaccount "everest-operators-installer" not found`; the install plan stays `APPROVED false` | A TimeOps version that deleted the job's ServiceAccount (a `hook-succeeded` hook) before the job ran. Apply again with a current TimeOps: the hooks are created again and deleted only after the job succeeded |
| `PodSchedulingPolicy everest-default-mysql: still present after …s` | A TimeOps version that deleted the chart's default scheduling policies (post-install hooks kept with `helm.sh/resource-policy: keep`; a finalizer blocks their deletion) before applying them again. Release the stuck one (`kubectl patch podschedulingpolicy <name> --type merge -p '{"metadata":{"finalizers":null}}'`) and apply again with a current TimeOps |
| The apply waits on a post-install job, then fails | OLM could not install the operator: `kubectl -n everest get subscription,installplan,csv` and the `catalog-operator` log in `everest-olm` |
| `packages.operators.coreos.com` errors, `packageserver` not ready | Its certificate: check the `Certificate` in `everest-olm` is ready (cert-manager) |
| A database stays initializing, two operators log about it | Another Percona operator watches all namespaces: narrow it ("Before you start") |
| Backup fails with `AccessDenied` | The key may not use the bucket (step 3): [check the key](s3-bucket.md#check-the-key) |
| Backup fails with host errors | Endpoint or path-style setting (step 3) |
| Adding the storage fails: "unable to connect to s3. Check your credentials" with a storage hostname behind Cloudflare; the `everest-server` log shows `HeadBucket … StatusCode: 403` | Cloudflare rewrites a header the S3 client signs ([S3 storage behind Cloudflare](s3-bucket.md#behind-cloudflare)). Use an endpoint that does not pass Cloudflare, e.g. the in-cluster one (step 3) |
