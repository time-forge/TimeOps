# Walkthrough: MongoDB backups to ObjectStore (Percona Operator)

Back up the MongoDB of [MongoDB with the Percona Operator](mongodb-psmdb.md) to a bucket on
[ObjectStore](objectstore.md): a full backup every night, the oplog all the time (point-in-time recovery), the last 7
nights kept. The operator does the backups with **Percona Backup for MongoDB** (PBM), an agent it runs next to every
MongoDB member; TimeOps only installs and applies.

> **Status.** Written against operator chart `psmdb-operator` `1.23.2` (operator 1.23.1) and PBM `2.15.0`; every
> manifest on this page was validated against the chart's CRDs. Steps 1–5 tested on k3s on 2026-11-30 with ObjectStore
> in the same cluster: storage `type: s3` works as is, an on-demand logical backup was `ready` in seconds, the oplog
> reached the bucket (`latestRestorableTime` set about 10 minutes later), and the test restore into a second database
> (17 seconds) brought back the document written before the backup. **The in-place and point-in-time restores (step
> 6) are not tested yet**: when they are, say so here and fix what differs.

> **Example values.** Database `mongo` in namespace `mongo` (from the MongoDB walkthrough). ObjectStore installed as in
> [its walkthrough](objectstore.md), in the same cluster: application `objectstore`, namespace `objectstore`, region
> `us-east-1`. Bucket `mongo-backups`, folder (prefix) `mongo`.

| Step | What |
|---|---|
| 1. Bucket and key | in ObjectStore: a bucket, a key limited to it, two workspace secrets |
| 2. The key in the cluster | an application `mongo-backup` holding only the key's Secret |
| 3. Turn backups on | the `backup` block of the `PerconaServerMongoDB` (one block replaced, nothing else) |
| 4. Check | the agent, the first backup, the oplog, the files in the bucket |
| 5. Test a restore | a second database from the backup, then delete it |
| 6. Restore for real | in place, to a backup or to a point in time |

## How it works

| Part | Does |
|---|---|
| **Full backup** | A logical copy of every database (`mongodump`-like, done by PBM), taken while MongoDB runs. A task takes one every night |
| **Oplog (PITR)** | MongoDB records every write in its oplog. With `pitr.enabled`, PBM uploads it in chunks (every 10 minutes by default) |
| **Restore** | A `PerconaServerMongoDBRestore` object: PBM loads a full backup and, for a point in time, replays the oplog up to that second |
| **Retention** | The task keeps the last 7 full backups; older ones and their oplog are deleted from the bucket |

```
operator ── adds the agent ──▶ pod mongo-rs0-0: mongod + backup-agent (pbm-agent)
                                                   │
                                                   ▼
                              ObjectStore bucket mongo-backups/mongo/
                                ├── 2026-11-30T02:00:21Z/            (a full backup; named by its start, UTC)
                                ├── 2026-11-30T02:00:21Z.pbm.json    (its description: PBM reads it to restore)
                                ├── pbmPitr/                         (oplog chunks)
                                └── .pbm.init                        (PBM's marker for the folder)
```

Compared with [PostgreSQL backups](postgres-cnpg-backup.md): no cert-manager and no plugin to install; PBM ships with
the operator. The backup settings live **inside** the `PerconaServerMongoDB` object (`spec.backup`), and a restore is
one small object you apply once with kubectl, not a new database.

- **Logical, not physical.** Logical backups are the default and restore without recreating the pods. Physical backups
  are faster for large databases but a restore deletes and recreates every pod, and a failed one is not rolled back.
  Start with logical.
- A replica set (`size: 3`) is not a backup: a mistaken `deleteMany` reaches every member. The bucket keeps the past.

## 1. Bucket and key

In the ObjectStore admin UI:

1. **Create bucket** `mongo-backups`.
2. **Access keys → Generate Access Key**: description `mongo backups`, S3 access **Bucket policies only**, role
   **S3 only**. Copy the access key id (`TS…`) and the secret key now: the secret is never shown again.
3. The bucket → **Policy → Add policy**, replace the example with:

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Sid": "MongoBackupBucket",
         "Effect": "Allow",
         "Principal": { "AWS": "<access key id>" },
         "Action": ["s3:ListBucket"],
         "Resource": "arn:aws:s3:::mongo-backups"
       },
       {
         "Sid": "MongoBackupObjects",
         "Effect": "Allow",
         "Principal": { "AWS": "<access key id>" },
         "Action": ["s3:GetObject", "s3:PutObject", "s3:DeleteObject", "s3:AbortMultipartUpload"],
         "Resource": "arn:aws:s3:::mongo-backups/*"
       }
     ]
   }
   ```

   **Replace both `<access key id>` with the real key id** (`TS…`) before **Save**. ObjectStore saves the placeholder
   as it is: the policy then allows nobody, and every upload fails with `AccessDenied`.

   The key must read (restore, resync) and delete (retention); it reaches this one bucket and nothing else.
4. Optional, recommended: turn on **versioning** for the bucket, and add a **lifecycle rule** that deletes noncurrent
   versions after 7 days. Then a stolen key that deletes backups leaves you a week to recover them.

**Secrets → New secret**, in a group the `mongo-backup` application of step 2 will use (`default` is fine):

| Secret | Value |
|---|---|
| `MONGO_BACKUP_S3_KEY_ID` | the access key id (`TS…`) |
| `MONGO_BACKUP_S3_SECRET` | the secret key |

## 2. The key in the cluster

The operator reads the bucket's key from a Secret in the database's namespace. For a database that already runs, keep
it in an application of its own, so the `mongo` application changes as little as possible. Creating `mongo` now? The
[MongoDB walkthrough](mongodb-psmdb.md#3-create-the-database) has this Secret and the backup block commented in its
manifest: uncomment them there (its "Backups" paragraph) instead of steps 2–3, and continue with step 4.

**Applications → New application**:

| Field | Value |
|---|---|
| Cluster | the database's cluster |
| Name | `mongo-backup` |
| Namespace | `mongo` (the database's namespace) |
| Source | **Plain YAML** |
| Secret groups | the group holding the two secrets of step 1 |

Manifests:

```yaml
# The bucket's key. TimeOps fills it in from the workspace secrets at apply time.
apiVersion: v1
kind: Secret
metadata:
  name: mongo-backup-s3
type: Opaque
stringData:
  AWS_ACCESS_KEY_ID: ${{ secrets.MONGO_BACKUP_S3_KEY_ID }}       # the key names PBM expects, also for ObjectStore
  AWS_SECRET_ACCESS_KEY: ${{ secrets.MONGO_BACKUP_S3_SECRET }}
```

**Create application** → **Plan** (one `create`) → **Apply**.

## 3. Turn backups on

Open the application **`mongo`** → **Manifests**. In the `PerconaServerMongoDB`, **replace only the `backup:` block**
(from the MongoDB walkthrough it reads `enabled: false` and an `image`) with the one below. Leave everything else as
it is: users, replica sets, resources.

```yaml
  backup:
    enabled: true
    image: percona/percona-backup-mongodb:2.15.0   # keep the image you had
    storages:
      objectstore:                                   # the storage's name, used by tasks, backups and restores
        type: s3
        main: true                                 # the oplog goes to the main storage
        s3:
          bucket: mongo-backups
          prefix: mongo                            # a folder per database; restores must use the same prefix
          region: us-east-1
          endpointUrl: http://objectstore-s3.objectstore.svc.cluster.local:9000   # ObjectStore's S3 Service, inside the cluster
          forcePathStyle: true                     # bucket in the path; a bucket subdomain of a Service does not resolve
          credentialsSecret: mongo-backup-s3       # the Secret of step 2
    pitr:
      enabled: true                                # upload the oplog: restore to any second since the oldest backup
    tasks:
      - name: nightly
        enabled: true
        schedule: "0 2 * * *"                      # 02:00 every day, five fields (the operator's clock: UTC)
        type: logical
        storageName: objectstore
        retention:
          type: count
          count: 7                                 # keep the last 7 nightly backups
          deleteFromStorage: true                  # and delete older ones from the bucket
```

The Secret of step 2 must exist before this apply: the operator configures backups before anything else it still
has to do (users included), and stops there while the Secret is missing.

**Plan**: exactly one `update`, the `PerconaServerMongoDB`. Anything else in the plan means something else changed:
stop and look before applying. Then **Apply**.

- **The pods restart once.** The operator adds the `backup-agent` container to every member. With `size: 1` the
  database is unavailable for a short time; apply when that is acceptable.
- **The oplog starts with the first full backup.** Until a full backup exists, nothing is uploaded and there is no
  point in time to restore to. Take one now (step 4) instead of waiting for the night.

**Stopping backups**: set `enabled: false` on the task and on `pitr` (or `backup.enabled: false`) and apply, then
uninstall `mongo-backup`. The other way round, the agent keeps a storage whose key is gone and fails.

## 4. Check

**The agent.** The pod `mongo-rs0-0` has a `backup-agent` container (cluster → **Workloads → Pods**). Its log shows
PBM's work:

```bash
kubectl -n mongo logs mongo-rs0-0 -c backup-agent --since=10m | tail -20
```

**A backup now** (the first one, and before an upgrade or a migration): apply a backup object with a new name each
time:

```bash
kubectl apply -n mongo -f - <<'EOF'
apiVersion: psmdb.percona.com/v1
kind: PerconaServerMongoDBBackup
metadata:
  name: mongo-manual-1                         # a new name for each backup
  finalizers:
    - percona.com/delete-backup                # deleting this object also deletes the backup from the bucket
spec:
  clusterName: mongo
  storageName: objectstore
  type: logical
EOF
kubectl -n mongo get psmdb-backup -w
# NAME             CLUSTER   STORAGE     DESTINATION                                     TYPE      SIZE      STATUS    COMPLETED   AGE
# mongo-manual-1   mongo     objectstore   s3://mongo-backups/mongo/2026-11-30T07:57:26Z   logical   57.69KB   ready     5s          11s
```

`requested` and `running` come first (seconds for a small database); `ready` means done, `error` shows its reason in
`kubectl -n mongo describe psmdb-backup <name>`. Do not add one-off backups to the application's manifests: each
apply would keep the old one, not take a new one. The nightly task creates its own objects (`cron-mongo-…`).

**The oplog.** After about 10 minutes, the backup knows the latest time you can restore to:

```bash
kubectl -n mongo get psmdb-backup mongo-manual-1 -o jsonpath='{.status.latestRestorableTime}{"\n"}'
# 2026-11-30T08:08:01Z
```

It moves forward every 10 minutes while the database runs: you can restore to any second between the backup and
this time. Empty for the first 10 minutes after the first backup.

**The bucket.** ObjectStore admin UI → bucket `mongo-backups` → folder `mongo/`: per backup a folder and a `.pbm.json`
named by its start time in UTC (`2026-11-30T07:57:26Z`), `pbmPitr/` for the oplog, and `.pbm.init`. The admin UI shows
file times in your browser's time zone; the names are UTC. Do not delete or move files by hand: retention and deleting
a backup object keep the folder and PBM's view of it in step. Manual backups do not count toward the 7 kept by the
nightly task; they stay until you delete their object.

## 5. Test a restore

A backup you never restored is a hope. Restore into a **second** database next to the first, look at the data, delete
it. Your `mongo` keeps running.

1. In `mongo`, note a document to look for later: Pod `mongo-rs0-0`, container `mongod` → **Shell**:

   ```bash
   mongosh "mongodb://app@127.0.0.1:27017/app?authSource=app" \
     --eval 'db.restore_check.insertOne({ at: new Date() }); printjson(db.restore_check.find().toArray())'
   ```

   Then take a backup (step 4, `mongo-manual-2`) and wait for `ready`.

2. **Copy the system users' Secret** to the new namespace. A logical restore brings back the users of the backup,
   including the operator's own (`backup`, `clusterAdmin`, …): the second database needs the same passwords, or the
   operator locks itself out after the restore. On a machine with kubectl:

   ```bash
   kubectl create namespace mongo-restore
   kubectl -n mongo get secret mongo-secrets -o go-template='{{range $k, $v := .data}}{{$k}}={{$v | base64decode}}{{"\n"}}{{end}}' \
     | kubectl -n mongo-restore create secret generic mongo-secrets --from-env-file=/dev/stdin
   ```

   Nothing is printed; the passwords go from one Secret to the other.

3. **Applications → New application**: name `mongo-restore`, namespace `mongo-restore`, Source **Plain YAML**, the
   group(s) holding `MONGO_APP_PASSWORD`, `MONGO_BACKUP_S3_KEY_ID` and `MONGO_BACKUP_S3_SECRET`:

   ```yaml
   apiVersion: v1
   kind: Secret
   metadata:
     name: mongo-app-user
   type: Opaque
   stringData:
     password: ${{ secrets.MONGO_APP_PASSWORD }}
   ---
   apiVersion: v1
   kind: Secret
   metadata:
     name: mongo-backup-s3
   type: Opaque
   stringData:
     AWS_ACCESS_KEY_ID: ${{ secrets.MONGO_BACKUP_S3_KEY_ID }}
     AWS_SECRET_ACCESS_KEY: ${{ secrets.MONGO_BACKUP_S3_SECRET }}
   ---
   apiVersion: psmdb.percona.com/v1
   kind: PerconaServerMongoDB
   metadata:
     name: mongo-restore
     finalizers:
       - percona.com/delete-psmdb-pods-in-order
       - percona.com/delete-psmdb-pvc            # a test copy: its volume goes with it
   spec:
     crVersion: 1.23.1
     image: percona/percona-server-mongodb:8.0.32-14
     upgradeOptions:
       apply: disabled
     unsafeFlags:
       replsetSize: true
     secrets:
       users: mongo-secrets                      # the copy of step 2
     users:
       - name: app
         db: app
         passwordSecretRef:
           name: mongo-app-user
           key: password
         roles:
           - name: readWrite
             db: app
     replsets:
       - name: rs0                               # the same replica set name as the original
         size: 1
         volumeSpec:
           persistentVolumeClaim:
             resources:
               requests:
                 storage: 10Gi
     sharding:
       enabled: false
     backup:
       enabled: true                             # the restore runs through the backup agent
       image: percona/percona-backup-mongodb:2.15.0
       storages:
         objectstore:
           type: s3
           s3:
             bucket: mongo-backups
             prefix: mongo-restore               # its own folder: never the original's
             region: us-east-1
             endpointUrl: http://objectstore-s3.objectstore.svc.cluster.local:9000
             forcePathStyle: true
             credentialsSecret: mongo-backup-s3
   ```

   No `pitr` and no `tasks`: this copy never backs itself up. **Plan** → **Apply**, and wait until `mongo-restore-rs0-0`
   is `Running` with all containers ready.

4. Wait until `kubectl -n mongo-restore get psmdb` shows `ready` (pods `2/2` alone is not enough: a restore sent
   while it is `initializing` does not start). Then restore the backup of point 1 into it. **Replace the example
   `destination`** with your backup's `DESTINATION` from `kubectl -n mongo get psmdb-backup`:

   ```bash
   kubectl apply -n mongo-restore -f - <<'EOF'
   apiVersion: psmdb.percona.com/v1
   kind: PerconaServerMongoDBRestore
   metadata:
     name: restore-test-1
   spec:
     clusterName: mongo-restore
     backupSource:
       type: logical
       destination: s3://mongo-backups/mongo/2026-11-30T07:57:26Z   # an example: YOUR backup's DESTINATION
       s3:
         bucket: mongo-backups
         prefix: mongo                           # the original's folder
         region: us-east-1
         endpointUrl: http://objectstore-s3.objectstore.svc.cluster.local:9000
         forcePathStyle: true
         credentialsSecret: mongo-backup-s3
   EOF
   kubectl -n mongo-restore get psmdb-restore -w
   # NAME             CLUSTER         STATUS      AGE
   # restore-test-1   mongo-restore   requested   0s
   # restore-test-1   mongo-restore   running     11s
   # restore-test-1   mongo-restore   ready       17s
   ```

   `ready` means done (`rejected` or `error`: `kubectl -n mongo-restore describe psmdb-restore restore-test-1`). A
   wrong `destination` or a database still `initializing` leaves the status empty: delete the restore object, fix
   it, apply again.

5. Pod `mongo-restore-rs0-0`, container `mongod` → **Shell**:

   ```bash
   mongosh "mongodb://app@127.0.0.1:27017/app?authSource=app" --eval 'printjson(db.restore_check.find().toArray())'
   ```

   The document from point 1 is there: the restore works. An empty list (`[]`) or no output: the restore has not run.

6. **Uninstall** `mongo-restore` (its volume goes with it, through the `delete-psmdb-pvc` finalizer); delete the
   namespace `mongo-restore` to drop the copied Secret. The bucket is not touched: the test copy wrote nothing to
   `mongo/`.

## 6. Restore for real

The restore runs **in place**: the `mongo` application, its manifests, its Services and connection strings stay; the
data is replaced. Applications get errors while it runs (a logical restore does not recreate the pods, but the data is
reloaded). The database must be running.

**To a backup** (the state of a nightly or manual backup):

```bash
kubectl -n mongo get psmdb-backup                 # pick one in state ready
kubectl apply -n mongo -f - <<'EOF'
apiVersion: psmdb.percona.com/v1
kind: PerconaServerMongoDBRestore
metadata:
  name: restore-1                                # a new name for each restore
spec:
  clusterName: mongo
  backupName: mongo-manual-2                     # the backup object's name
EOF
kubectl -n mongo get psmdb-restore -w
```

**To a point in time** (just before a mistake): add `pitr` and name a backup taken **before** that time:

```yaml
spec:
  clusterName: mongo
  backupName: cron-mongo-20261130020000-xxxxx    # a full backup older than the time below
  pitr:
    type: date
    date: "2026-11-30 14:32:00"                  # an example: YOUR time, UTC, format YYYY-MM-DD HH:MM:SS
```

`type: latest` (without `date`) restores to the last uploaded oplog chunk. The time must lie between the backup and
the backup's `latestRestorableTime` (step 4); write down the current time (`date -u`) before you start, so you know
the mistake is older.

After a restore:

- **Take a full backup** (step 4) right away. Point-in-time recovery continues from a full backup taken after the
  restore, not across it.
- The users and their passwords come from the backup. `MONGO_APP_PASSWORD` must still match, or apply `mongo` once so
  the operator sets it again.
- Keep the `PerconaServerMongoDBRestore` object as a record or delete it; deleting it changes nothing.

## Good to know

- **Backups do not include the master key of TimeOps or the workspace secrets.** The users and passwords are in the
  backup (in MongoDB); `MONGO_APP_PASSWORD` in TimeOps must match for applications to connect.
- **Encryption.** Data reaches ObjectStore over plain HTTP inside the cluster and is stored as written. ObjectStore in
  another place: use its `https://` URL as `endpointUrl`.
- **Size 1.** PBM prefers a secondary for backups; with one member it uses the primary. That works but adds load to
  the only member during the backup; schedule it at a quiet hour.
- **Deleting a backup object deletes the backup** from the bucket (finalizer `percona.com/delete-backup`), and
  deleting a full backup also deletes the oplog that depends on it. Retention does the same for the nightly ones.
- **Uninstalling `mongo`** keeps the bucket and, by default, the volumes (see the MongoDB walkthrough). The backup
  objects (`psmdb-backup`) of the namespace stay too.
- **Several databases.** Give each `PerconaServerMongoDB` its own `prefix` in the same bucket (`mongo`, `orders`, …).

## When something fails

| Symptom | Likely cause |
|---|---|
| Step 3: the plan shows more than the `PerconaServerMongoDB` | Someone changed the `mongo` manifests or the cluster since the last apply: look at the diff before applying |
| `kubectl -n mongo get psmdb` shows `error`; `.status.message`: `get s3 credentials secret: Secret "mongo-backup-s3" not found`; the `app` user cannot log in (`Authentication failed`) | The Secret of step 2 is missing (or in another namespace). The operator stops at the backup settings and creates no users until it exists. Apply `mongo-backup`; the operator continues by itself within a minute |
| No `backup-agent` container after the apply | `backup.enabled` is still `false`, or the operator has not reconciled yet: `kubectl -n mongo get psmdb` and the operator pod's log |
| Backup `error`, agent log `AccessDenied` | The key is valid but the bucket policy does not allow it: `Principal` still reads `<access key id>`, the key id differs from `AWS_ACCESS_KEY_ID` in `mongo-backup-s3`, or the policy is on another bucket (step 1). To confirm, switch the key to **All buckets** for a minute: if the errors stop, fix the policy and switch back |
| Backup `error`, `no such host` / `connection refused` | Wrong `endpointUrl`: ObjectStore's Service is `<application>-s3` in its namespace, port 9000 |
| Backup `error`, upload or signature errors with `type: s3` | PBM's own advice for some S3-compatible stores: use `type: minio` with the same fields under `minio:` (`endpointUrl` without `http://`, `secure: false` for plain HTTP) |
| Backup stays `requested` or `waiting` | The agent is not ready or another backup or restore runs: the agent's log says which |
| `latestRestorableTime` stays empty | No full backup has completed since `pitr` was enabled (step 4), or `pitr.enabled` is not applied |
| Restore `rejected` | The backup is not `ready`, the `pitr.date` is outside the restorable range, or its format is not `YYYY-MM-DD HH:MM:SS` |
| Test restore: the operator cannot log in to `mongo-restore` after the restore | The system users' Secret was not copied (step 5.2): the restore brought back the original's passwords |
