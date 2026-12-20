# Walkthrough: PostgreSQL backups to ObjectStore (CloudNativePG)

Back up the PostgreSQL of [PostgreSQL with CloudNativePG](postgres-cnpg.md) to a bucket on
[ObjectStore](objectstore.md): WAL archiving all the time, a base backup every night, 30 days kept, and a restore to any
second within them (point-in-time recovery). CloudNativePG does the backups with its **Barman Cloud Plugin**; TimeOps
only installs and applies.

> **Status.** Written against cert-manager `v1.21.3`, chart `plugin-barman-cloud` `0.9.0` (plugin `v0.16.0`) and
> CloudNativePG `1.30.1` (chart `0.29.1`). Both charts were rendered with `helm template`, and every manifest on this
> page was validated against the CRDs of those versions. **Tested end to end** on k3s on 2026-11-30 with ObjectStore in
> the same cluster: WAL archiving and an on-demand base backup `completed`; the test restore (step 6) brought back the
> row written just before (recovery job about 30 seconds on a small database); the point-in-time restore in place
> (step 7, application deleted and created again) left out a `DELETE` made after the target time, came up on
> timeline 2 and archived into `postgres-2/`.

> **Example values.** Database `postgres` in namespace `postgres` (from the PostgreSQL walkthrough). ObjectStore
> installed as in [its walkthrough](objectstore.md), in the same cluster: application `objectstore`, namespace
> `objectstore`, region `us-east-1`. Bucket `postgres-backups`.

| Step | What |
|---|---|
| 1. cert-manager | once per cluster; the plugin needs it |
| 2. Barman Cloud Plugin | once per cluster, next to the CloudNativePG operator |
| 3. Bucket and key | in ObjectStore: a bucket, a key limited to it, two workspace secrets |
| 4. Turn backups on | an application `postgres-backup` (`ObjectStore`, `ScheduledBackup`); one `plugins` block added to the `Cluster` |
| 5. Check | WAL archiving, the first backup, the files in the bucket |
| 6. Test a restore | a second database from the backup, then delete it |
| 7. Restore for real | point-in-time, in place of `postgres` |

## How it works

| Part | Does |
|---|---|
| **WAL archiving** | PostgreSQL writes every change to its WAL (write-ahead log) first. Every finished WAL file (16 MB, or at most 5 minutes) is uploaded to the bucket |
| **Base backup** | A copy of the whole data directory, taken while the database runs. `ScheduledBackup` takes one every night |
| **Restore** | A **new** `Cluster` starts from the newest base backup before the time you pick, then replays the WAL files up to that second |
| **Retention** | `30d`: you can restore to any point in the last 30 days. Older base backups and WAL files are deleted from the bucket |

The pieces:

```
CloudNativePG operator ──gRPC + mTLS──▶ Barman Cloud Plugin        (namespace cnpg-system)
                                          │ adds a sidecar to each PostgreSQL pod
pod postgres-1 ── sidecar plugin-barman-cloud ──▶ ObjectStore bucket postgres-backups/postgres/
                                                       ├── wals/   (WAL archive)
                                                       └── base/   (base backups)
```

- **Why cert-manager.** The operator and the plugin are two programs that talk over gRPC with mutual TLS, so only the
  operator can order backups and restores. The plugin's chart asks cert-manager for those certificates and
  cert-manager renews them. Without cert-manager, the plugin's chart does not apply.
- **Why a plugin.** Configuring backups inside the `Cluster` (`spec.backup.barmanObjectStore`) still works but is
  deprecated. The plugin replaces it and is what CloudNativePG documents now.
- A replica set or `instances: 3` is not a backup: a mistaken `DELETE` reaches every replica. The bucket keeps the
  past.

## 1. cert-manager (once per cluster)

Skip this step when the cluster already has cert-manager (cluster → **Workloads → Deployments**, namespace
`cert-manager`).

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

The same cert-manager can later issue Let's Encrypt certificates for Ingresses.

## 2. Barman Cloud Plugin (once per cluster)

The plugin **must** run in the operator's namespace (`cnpg-system` in the PostgreSQL walkthrough): the operator only
looks for plugins there. It needs CloudNativePG **1.30 or newer**.

**Applications → New application** (or **Charts** → repository **CloudNativePG**):

| Field | Value |
|---|---|
| Cluster | your cluster |
| Name | `plugin-barman-cloud` (the Deployment takes this name) |
| Namespace | `cnpg-system` |
| Source | **Helm repository** |
| Repository URL | `https://cloudnative-pg.github.io/charts` |
| Chart | `plugin-barman-cloud` |
| Version | `0.9.0` (pin it; the chart only supports the newest plugin release) |
| Values | empty |

**Create application** → **Plan** → **Apply**. It installs the `ObjectStore` CRD, the plugin Deployment, the Service
`barman-cloud`, a self-signed `Issuer` and two `Certificate`s (`barman-cloud-client`, `barman-cloud-server`) that
cert-manager turns into Secrets. The plugin pod waits for those Secrets, then becomes `Running 1/1`.

- Plan fails with `the cluster does not serve cert-manager.io/v1 Certificate`: cert-manager is not installed yet
  (step 1).
- The Service name `barman-cloud` is fixed: the certificates are issued for it.
- Uninstalling the plugin keeps the `ObjectStore` CRD (TimeOps never prunes CRDs). Backups stop until it is back.

## 3. Bucket and key

In the ObjectStore admin UI:

1. **Create bucket** `postgres-backups`.
2. **Access keys → Generate Access Key**: description `postgres backups`, S3 access **Bucket policies only**, role
   **S3 only**. Copy the access key id (`TS…`) and the secret key now: the secret is never shown again.
3. The bucket → **Policy → Add policy**, replace the example with (your key id in both `Principal`s):

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Sid": "PostgresBackupBucket",
         "Effect": "Allow",
         "Principal": { "AWS": "<access key id>" },
         "Action": ["s3:ListBucket"],
         "Resource": "arn:aws:s3:::postgres-backups"
       },
       {
         "Sid": "PostgresBackupObjects",
         "Effect": "Allow",
         "Principal": { "AWS": "<access key id>" },
         "Action": ["s3:GetObject", "s3:PutObject", "s3:DeleteObject", "s3:AbortMultipartUpload"],
         "Resource": "arn:aws:s3:::postgres-backups/*"
       }
     ]
   }
   ```

   **Replace both `<access key id>` with the real key id** (`TS…`) before **Save**. ObjectStore saves the placeholder
   as it is: the policy then allows nobody, and every upload fails with `AccessDenied`.

   Unlike the [TimeOps backup](timeops-backup-objectstore.md) key, this key must read (restore, checks) and delete
   (retention). It reaches this one bucket and nothing else.
4. Optional, recommended: turn on **versioning** for the bucket, and add a **lifecycle rule** that deletes noncurrent
   versions after 7 days. Then a stolen key that deletes backups leaves you a week to recover them.

**Secrets → New secret**, in a group the `postgres-backup` application of step 4 will use (`default` is fine):

| Secret | Value |
|---|---|
| `POSTGRES_BACKUP_S3_KEY_ID` | the access key id (`TS…`) |
| `POSTGRES_BACKUP_S3_SECRET` | the secret key |

## 4. Turn backups on

The backup objects go into an application of their own, **`postgres-backup`**, in the database's namespace. The
`postgres` application only gets one `plugins` block in its `Cluster`: nothing else in its manifests changes, so
resources, storage or settings someone tuned there stay as they are. Three applies, in this order, so that nothing
points to an object that does not exist yet.

### 4.1 The object store

**Applications → New application**:

| Field | Value |
|---|---|
| Cluster | the database's cluster |
| Name | `postgres-backup` |
| Namespace | `postgres` (the database's namespace: the plugin reads the `ObjectStore` from there) |
| Source | **Plain YAML** |
| Variable groups | the group holding the two secrets of step 3 |

Manifests:

```yaml
# The bucket's key. TimeOps fills it in from the workspace secrets at apply time.
apiVersion: v1
kind: Secret
metadata:
  name: postgres-backup-s3
type: Opaque
stringData:
  ACCESS_KEY_ID: ${{ secrets.POSTGRES_BACKUP_S3_KEY_ID }}
  ACCESS_SECRET_KEY: ${{ secrets.POSTGRES_BACKUP_S3_SECRET }}
  REGION: us-east-1                             # ObjectStore's region (default us-east-1)
---
# Where backups go. One ObjectStore serves every Cluster of the namespace:
# each one writes under its own folder (the Cluster's name).
apiVersion: barmancloud.cnpg.io/v1
kind: ObjectStore
metadata:
  name: objectstore
spec:
  retentionPolicy: "30d"                        # restore to any point of the last 30 days
  configuration:
    destinationPath: s3://postgres-backups/
    endpointURL: http://objectstore-s3.objectstore.svc.cluster.local:9000   # ObjectStore's S3 Service, inside the cluster
    s3AddressingStyle: path                     # bucket in the path; a bucket subdomain of a Service does not resolve
    s3Credentials:
      accessKeyId:
        name: postgres-backup-s3
        key: ACCESS_KEY_ID
      secretAccessKey:
        name: postgres-backup-s3
        key: ACCESS_SECRET_KEY
      region:
        name: postgres-backup-s3
        key: REGION
    wal:
      compression: gzip
    data:
      compression: gzip
```

**Create application** → **Plan** (two `create`) → **Apply**. Nothing is backed up yet.

ObjectStore in **another** cluster or elsewhere: set `endpointURL` to its public URL (`https://s3.example.com`). Behind
Cloudflare Tunnel, keep in mind the 100 MB per request limit; barman uploads large files in parts.

### 4.2 WAL archiving in the database

Open the application **`postgres`** → **Manifests**. In the `Cluster`, add this block under `spec:` (anywhere at that
level) and change nothing else:

```yaml
  plugins:
    - name: barman-cloud.cloudnative-pg.io
      isWALArchiver: true
      parameters:
        barmanObjectName: objectstore             # the ObjectStore of step 4.1
```

**Plan**: exactly one `update`, the `Cluster`. Anything else in the plan means something else changed: stop and look
before applying. Then **Apply**.

- **The pod restarts once.** The operator adds the plugin's sidecar (`plugin-barman-cloud`) to the PostgreSQL pods;
  with `instances: 1` the database is unavailable for a few seconds. Apply when that is acceptable.
- From now on every WAL file goes to the bucket. Restores also need a base backup: step 4.3.

### 4.3 Nightly base backups

Open **`postgres-backup`** → **Manifests**, add at the end:

```yaml
---
apiVersion: postgresql.cnpg.io/v1
kind: ScheduledBackup
metadata:
  name: postgres-daily
spec:
  cluster:
    name: postgres                              # the Cluster's name
  schedule: "0 0 2 * * *"                       # 02:00 UTC every day; six fields, the first is seconds
  immediate: true                               # also take one right after the apply
  backupOwnerReference: self                    # the Backup objects go away with this ScheduledBackup
  method: plugin                                # required: the default method is the deprecated in-tree one
  pluginConfiguration:
    name: barman-cloud.cloudnative-pg.io
```

**Plan** (one `create`) → **Apply**. TimeOps reports the application healthy when the objects are applied; whether
backups work shows in step 5.

**Stopping backups** goes backwards: remove the `plugins` block from the `Cluster` first, then uninstall
`postgres-backup`. The other way round, the database keeps pointing at an `ObjectStore` that is gone and its WAL
archiving fails.

## 5. Check

**WAL archiving.** On the application page, the card of the `Cluster` `postgres` shows its events. With kubectl:

```bash
kubectl -n postgres get cluster postgres \
  -o jsonpath='{range .status.conditions[?(@.type=="ContinuousArchiving")]}{.status} {.message}{"\n"}{end}'
# True Continuous archiving is working
```

`True` alone does not prove that uploads work: it was seen `True` while every upload failed with `AccessDenied`.
Confirm with the sidecar's log (no `AccessDenied`, no `ERROR`) and with `wals/` in the bucket:

```bash
kubectl -n postgres logs postgres-1 -c plugin-barman-cloud --since=10m | grep -E 'ERROR|AccessDenied' | tail -5
```

**The first backup** (from `immediate: true`):

```bash
kubectl -n postgres get backups
# NAME                            AGE   CLUSTER    METHOD   PHASE       ERROR
# postgres-daily-20261130143000   2m    postgres   plugin   completed
```

`started` lasts from seconds (a new, small database) to minutes, depending on the size. `failed` shows its reason in the `ERROR` column and in
`kubectl -n postgres describe backup <name>`.

**The bucket.** ObjectStore admin UI → bucket `postgres-backups`: a folder `postgres/` with `wals/` and `base/`.

**The sidecar's log**, when something fails: cluster → **Workloads → Pods** → `postgres-1` → **Logs**, container
`plugin-barman-cloud`.

**A backup now** (before an upgrade, a migration, or to retry a failed one): apply a `Backup` with a new name each
time:

```bash
kubectl apply -n postgres -f - <<'EOF'
apiVersion: postgresql.cnpg.io/v1
kind: Backup
metadata:
  name: postgres-manual-1                       # a new name for each backup
spec:
  cluster:
    name: postgres
  method: plugin
  pluginConfiguration:
    name: barman-cloud.cloudnative-pg.io
EOF
kubectl -n postgres get backups -w
```

With the [`cnpg` kubectl plugin](https://cloudnative-pg.io/documentation/current/kubectl-plugin/) installed
(`kubectl krew install cnpg`), `kubectl cnpg backup -n postgres postgres --method=plugin
--plugin-name=barman-cloud.cloudnative-pg.io` does the same. Do not add one-off `Backup` objects to the application's
manifests: each apply would keep the old one, not take a new one.

## 6. Test a restore

A backup you never restored is a hope. Restore into a **second** database next to the first, look at the data,
delete it. Your `postgres` keeps running.

1. In the `postgres` database, note a row to look for later: Pod `postgres-1` → **Shell**:

   ```bash
   psql -d app -c "create table if not exists restore_check(at timestamptz default now()); insert into restore_check default values; select * from restore_check;"
   ```

   The row is in the bucket once its WAL file is archived (at the latest after `archive_timeout`, 5 minutes). To
   archive it now, close the current WAL file:

   ```bash
   psql -d app -c "select pg_switch_wal();"
   ```

2. **Applications → New application**: name `postgres-restore`, namespace `postgres-restore`, Source **Plain YAML**,
   the same variable group. The ObjectStore and its Secret are per namespace, so they come along:

   ```yaml
   apiVersion: v1
   kind: Secret
   metadata:
     name: postgres-backup-s3
   type: Opaque
   stringData:
     ACCESS_KEY_ID: ${{ secrets.POSTGRES_BACKUP_S3_KEY_ID }}
     ACCESS_SECRET_KEY: ${{ secrets.POSTGRES_BACKUP_S3_SECRET }}
     REGION: us-east-1
   ---
   apiVersion: barmancloud.cnpg.io/v1
   kind: ObjectStore
   metadata:
     name: objectstore
   spec:
     configuration:
       destinationPath: s3://postgres-backups/
       endpointURL: http://objectstore-s3.objectstore.svc.cluster.local:9000
       s3AddressingStyle: path
       s3Credentials:
         accessKeyId:
           name: postgres-backup-s3
           key: ACCESS_KEY_ID
         secretAccessKey:
           name: postgres-backup-s3
           key: ACCESS_SECRET_KEY
         region:
           name: postgres-backup-s3
           key: REGION
   ---
   apiVersion: postgresql.cnpg.io/v1
   kind: Cluster
   metadata:
     name: postgres-restore
   spec:
     instances: 1
     storage:
       size: 10Gi                                # at least the size of the original
     bootstrap:
       recovery:
         source: origin                          # the latest point in the archive
     externalClusters:
       - name: origin                            # the backup to restore from
         plugin:
           name: barman-cloud.cloudnative-pg.io
           parameters:
             barmanObjectName: objectstore
             serverName: postgres                # the folder of the original Cluster in the bucket
   ```

   No `plugins` section and no `retentionPolicy`: this copy reads the archive and never writes to it or deletes from
   it.

3. **Plan** → **Apply**. A `postgres-restore-1-full-recovery-…` job downloads the base backup and replays the WAL,
   then `postgres-restore-1` starts. Pod `postgres-restore-1` → **Shell**:

   ```bash
   psql -d app -c "select * from restore_check;"
   ```

   The row from point 1 is there: the restore works.

4. **Uninstall** `postgres-restore`. Its `Cluster` and volume go with it; the bucket is not touched.

## 7. Restore for real

**To a point in time.** Without a target, a restore replays every WAL file in the bucket, up to the last
transaction, so a mistake (a `DELETE` without `WHERE`, a dropped table) is replayed too. With `recoveryTarget`, the
replay stops at that time and everything after it is left out. It works in both restores (the test copy of step 6
and the in-place restore below), inside the `Cluster`'s `bootstrap.recovery`:

```yaml
  bootstrap:
    recovery:
      source: origin
      recoveryTarget:
        targetTime: "2026-11-30T14:32:00Z"       # an example: YOUR time, UTC (Z), just before the mistake
```

**Replace the example time with yours** (the times on this page are examples). The time must lie after the base
backup it starts from and before the last transaction in the archived WAL; otherwise the recovery job fails with
*recovery ended before configured recovery target was reached* and retries. Find the time of the mistake in the
PostgreSQL log, or pick one a few minutes before it. Before you uninstall the database, write down the current time
(`select now() at time zone 'utc';`): the time you pick must be earlier.

**In place of `postgres`**, so applications keep connecting to `postgres-rw.postgres.svc`. The `ObjectStore` stays
(it belongs to `postgres-backup`), so only the `Cluster` changes:

1. Take note of the time to restore to. If the database still runs, take a backup now (step 5).
2. **Uninstall** `postgres`. This deletes the `Cluster` and its volume; the application, its manifests and the bucket
   stay. The nightly backups fail until the database is back.
3. Open `postgres` → **Manifests**. In the `Cluster` only, make three changes and leave everything else (resources,
   storage, the credentials Secret) as it is:

   - replace the `bootstrap:` block (`initdb`) with:

     ```yaml
       bootstrap:
         recovery:
           source: origin
           recoveryTarget:
             targetTime: "2026-11-30T14:32:00Z"   # an example: put YOUR time; leave recoveryTarget out for the latest point
     ```

   - add under `spec:`:

     ```yaml
       externalClusters:
         - name: origin
           plugin:
             name: barman-cloud.cloudnative-pg.io
             parameters:
               barmanObjectName: objectstore
               serverName: postgres                # read from the old folder
     ```

   - in the `plugins` block of step 4.2, add `serverName` so the restored database archives to a **new folder**:

     ```yaml
           parameters:
             barmanObjectName: objectstore
             serverName: postgres-2                # new folder: the old one holds the history you restored from
     ```

   CloudNativePG refuses to archive into a folder that already holds another history, which protects the backups
   you just restored from.
4. **Plan** (the `Cluster` and the Secret as `create`) → **Apply**, then check as in step 5. The application user and
   its password come from the backup.

**The `postgres` application was deleted** (not only uninstalled), so its manifests are gone: create it again with
the fields of [the PostgreSQL walkthrough](postgres-cnpg.md#3-create-the-database) (name `postgres`, namespace
`postgres`, Plain YAML, the group holding `POSTGRES_PASSWORD`) and the whole manifest, with the three changes already
in it. Copy your own resources and storage if they differed:

```yaml
apiVersion: v1
kind: Secret
metadata:
  name: postgres-credentials
type: kubernetes.io/basic-auth
stringData:
  username: app
  password: ${{ secrets.POSTGRES_PASSWORD }}   # must match the password in the backup
---
apiVersion: postgresql.cnpg.io/v1
kind: Cluster
metadata:
  name: postgres
spec:
  instances: 1
  resources:
    requests:
      cpu: 250m
      memory: 1Gi
    limits:
      memory: 1Gi
  storage:
    size: 10Gi
  bootstrap:
    recovery:
      source: origin
      recoveryTarget:
        targetTime: "2026-11-30T14:32:00Z"     # an example: put YOUR time; leave recoveryTarget out for the latest point
  externalClusters:
    - name: origin
      plugin:
        name: barman-cloud.cloudnative-pg.io
        parameters:
          barmanObjectName: objectstore
          serverName: postgres                 # read from the old folder
  plugins:
    - name: barman-cloud.cloudnative-pg.io
      isWALArchiver: true
      parameters:
        barmanObjectName: objectstore
        serverName: postgres-2                 # write to a new folder
```

Before **Apply**, check that the namespace `postgres` holds no pod `postgres-1` and no PVC `postgres-1` from the old
database: the new one takes the same names.

**Why read from one folder and write to another.** The restored database replays the history up to the target time
and then goes on with a new history (a new PostgreSQL *timeline*), different from what happened after that time in
the old folder. Written into the same folder, the two histories would mix and the backups you restored from could be
overwritten; kept apart, the old folder still lets you restore to another time if the first choice was wrong. The
next restore reads `postgres-2` and writes `postgres-3`.

After the restore, WAL files, the nightly `ScheduledBackup` and retention all use the new folder (`ScheduledBackup`
names no folder: it follows `serverName` in the `Cluster`'s `plugins`). The new folder has **no base backup yet**:
take one now (step 5, "A backup now") instead of waiting for the night. Keep `serverName: postgres-2` in the
manifests from now on.

The old folder `postgres/` stays in the bucket until you delete it; retention only manages the folder the `Cluster`
writes to. Delete it once the new folder holds base backups and you no longer need a time before the restore.

## Good to know

- **Backups do not include the master key of TimeOps or the workspace secrets.** The database password is in the
  backup (in PostgreSQL); `POSTGRES_PASSWORD` in TimeOps must still match it for applications to connect.
- **Encryption.** Data reaches ObjectStore over plain HTTP inside the cluster and is stored as written. ObjectStore in
  another place: use its `https://` URL.
- **Cost.** WAL archiving uploads every change: a busy database fills the bucket faster than its own disk. Watch the
  bucket's size in ObjectStore the first weeks and adjust `retentionPolicy`.
- **One bucket for several databases.** Every `Cluster` writes to its own folder (its name), so a second database in
  the namespace only needs the `plugins` block in its `Cluster` and its own `ScheduledBackup` in `postgres-backup`.
- **Upgrading the plugin.** Change the chart version of `plugin-barman-cloud` and read its release notes first. The
  PostgreSQL pods get the new sidecar, which can restart them: upgrade when a short restart is acceptable.

## When something fails

| Symptom | Likely cause |
|---|---|
| Step 2: plan fails with `the cluster does not serve cert-manager.io/v1 Certificate` | cert-manager is not installed (step 1) |
| Step 2: plugin pod stays `ContainerCreating` | The certificates' Secrets do not exist yet: look at cert-manager's logs and the `Certificate`s' events |
| Step 4.1: plan fails with `the cluster does not serve barmancloud.cnpg.io/v1 ObjectStore` | The plugin's CRD is not in this cluster: `plugin-barman-cloud` was not applied (or its apply failed), it went to another cluster, or its values set `crds.create: false` (step 2). `kubectl get crd objectstores.barmancloud.cnpg.io` must find it |
| Step 4.2: the plan shows more than the `Cluster` | Someone changed the `postgres` manifests or the cluster since the last apply: look at the diff before applying |
| `Backup` `failed`: `cannot proceed with the backup as the cluster has no backup section` | `method: plugin` is missing from the `ScheduledBackup` / `Backup` |
| `Backup` `failed` or no sidecar in `postgres-1`: plugin `not found` | The plugin runs in another namespace than the operator: install it in `cnpg-system` |
| Sidecar log `AccessDenied` on `PutObject` / `ListObjectsV2` (even with `ContinuousArchiving` `True`), `Backup` `failed`: `exit status 1` | The key is valid but the bucket policy does not allow it: `Principal` still reads `<access key id>`, the key id in `Principal` differs from `ACCESS_KEY_ID` in `postgres-backup-s3`, the policy is not saved, or it is on another bucket (step 3). To confirm, switch the key to **All buckets** for a minute: if the errors stop, fix the policy and switch back |
| Sidecar log: `Could not connect to the endpoint URL` | Wrong `endpointURL`: ObjectStore's Service is `<application>-s3` in its namespace, port 9000 |
| Sidecar log: `x-amz-content-sha256` errors | Checksum headers of newer boto3: add `AWS_REQUEST_CHECKSUM_CALCULATION` and `AWS_RESPONSE_CHECKSUM_VALIDATION` = `when_required` under `spec.instanceSidecarConfiguration.env` of the `ObjectStore` |
| Restore: `Expected empty archive` | The restored `Cluster` archives into a folder that already has data: set a new `serverName` under `plugins` (step 7) |
| Restore: the `…-full-recovery` job fails again and again, its log reads `dial unix /controller/run/.s.PGSQL.5432: … no such file or directory` | PostgreSQL stopped during the recovery; the reason is in its own log, logged as `info`: `kubectl -n postgres logs <failed job pod> -c full-recovery \| grep '"logger":"postgres"' \| grep -E 'FATAL\|recovery'` |
| Restore: `FATAL recovery ended before configured recovery target was reached` | `targetTime` is later than the last archived transaction (the log line before it names it: `last completed transaction was at log time …`). Most often the example time was left in, or the time is not UTC. Uninstall, wait for the PVC to go, set an earlier time, apply again |
| Restore stops at an earlier time than asked | The WAL up to that time was not archived yet (archiving lags up to 5 minutes), or `targetTime` is not UTC |
