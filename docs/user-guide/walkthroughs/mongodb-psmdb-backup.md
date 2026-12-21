# Walkthrough: MongoDB backups to S3 storage (Percona Operator)

Back up the MongoDB of [MongoDB with the Percona Operator](mongodb-psmdb.md) to a bucket on
any S3-compatible storage: a full backup every night, the oplog all the time (point-in-time recovery), the last 7
nights kept. The operator does the backups with **Percona Backup for MongoDB** (PBM), an agent it runs next to every
MongoDB member; TimeOps only installs and applies.

> **Status.** Written against operator chart `psmdb-operator` `1.23.2` (operator 1.23.1) and PBM `2.15.0`; every
> manifest on this page was validated against the chart's CRDs. Steps 1–5 tested on k3s on 2026-11-30 with a
> self-hosted S3-compatible storage in the same cluster: storage `type: s3` works as is, an on-demand logical backup
> was `ready` in seconds, the oplog reached the bucket (`latestRestorableTime` set about 10 minutes later), and the
> test restore into a second database (17 seconds) brought back the document written before the backup. **The in-place
> and point-in-time restores (step 6) are not tested yet**: when they are, say so here and fix what differs.

> **Example values.** Database `mongo` in namespace `mongo` (from the MongoDB walkthrough). S3 endpoint
> `https://s3.example.com`, region `us-east-1`, bucket `mongo-backups`, folder (prefix) `mongo`: replace the endpoint
> and the region with those of your storage everywhere on this page.

| Step | What |
|---|---|
| 1. Bucket and key | on your S3 storage: a bucket and a key limited to it; in TimeOps: two workspace secrets |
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
                              S3 bucket mongo-backups/mongo/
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

On your S3 storage, following [A bucket and a key for backups](s3-bucket.md):

1. Create the bucket `mongo-backups`.
2. Create a key that can **list, read, write and delete** in this bucket and nowhere else: PBM reads for a restore and
   deletes for retention.
3. Recommended: versioning, with noncurrent versions deleted after 7 days.
4. [Check the key](s3-bucket.md#check-the-key) before going on: a wrong policy otherwise shows up only in step 4, as
   `AccessDenied` in the agent's log.

**Secrets → New secret**, in a group the `mongo-backup` application of step 2 will use (`default` is fine):

| Secret | Value |
|---|---|
| `MONGO_BACKUP_S3_KEY_ID` | the access key id |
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
| Variable groups | the group holding the two secrets of step 1 |

Manifests:

```yaml
# The bucket's key. TimeOps fills it in from the workspace secrets at apply time.
apiVersion: v1
kind: Secret
metadata:
  name: mongo-backup-s3
type: Opaque
stringData:
  AWS_ACCESS_KEY_ID: ${{ secrets.MONGO_BACKUP_S3_KEY_ID }}       # the names PBM expects, whatever the storage
  AWS_SECRET_ACCESS_KEY: ${{ secrets.MONGO_BACKUP_S3_SECRET }}
```

**Create & plan** (one `create`) → **Apply**.

## 3. Turn backups on

Open the application **`mongo`** → **Manifests**. In the `PerconaServerMongoDB`, **replace only the `backup:` block**
(from the MongoDB walkthrough it reads `enabled: false` and an `image`) with the one below. Leave everything else as
it is: users, replica sets, resources. For storage in the same cluster, `endpointUrl` is its Service:
`http://<service>.<namespace>.svc.cluster.local:<port>`.

```yaml
  backup:
    enabled: true
    image: percona/percona-backup-mongodb:2.15.0   # keep the image you had
    storages:
      s3-backup:                                   # the storage's name, used by tasks, backups and restores
        type: s3
        main: true                                 # the oplog goes to the main storage
        s3:
          bucket: mongo-backups
          prefix: mongo                            # a folder per database; restores must use the same prefix
          region: us-east-1
          endpointUrl: https://s3.example.com      # your storage's S3 endpoint
          forcePathStyle: true                     # bucket in the path: self-hosted storage rarely has bucket subdomains
          credentialsSecret: mongo-backup-s3       # the Secret of step 2
    pitr:
      enabled: true                                # upload the oplog: restore to any second since the oldest backup
    tasks:
      - name: nightly
        enabled: true
        schedule: "0 2 * * *"                      # 02:00 every day, five fields (the operator's clock: UTC)
        type: logical
        storageName: s3-backup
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
  storageName: s3-backup
  type: logical
EOF
kubectl -n mongo get psmdb-backup -w
# NAME             CLUSTER   STORAGE     DESTINATION                                     TYPE      SIZE      STATUS    COMPLETED   AGE
# mongo-manual-1   mongo     s3-backup   s3://mongo-backups/mongo/2026-11-30T07:57:26Z   logical   57.69KB   ready     5s          11s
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

**The bucket.** In your storage's web UI (or with `aws s3 ls`), `mongo-backups/mongo/` holds: per backup a folder and a
`.pbm.json` named by its start time in UTC (`2026-11-30T07:57:26Z`), `pbmPitr/` for the oplog, and `.pbm.init`. A web
UI may show file times in your own time zone; the names are UTC. Do not delete or move files by hand: retention and
deleting a backup object keep the folder and PBM's view of it in step. Manual backups do not count toward the 7 kept by
the nightly task; they stay until you delete their object.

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
         s3-backup:
           type: s3
           s3:
             bucket: mongo-backups
             prefix: mongo-restore               # its own folder: never the original's
             region: us-east-1
             endpointUrl: https://s3.example.com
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
         endpointUrl: https://s3.example.com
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
- **Encryption.** These backups are not encrypted before the upload: whoever can read the bucket can read the database.
  Use an `https://` endpoint for storage outside the cluster, and turn on the storage's encryption at rest if it has it.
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
| Backup `error`, agent log `AccessDenied` | The key is valid but may not use this bucket: its policy is missing, names another bucket or lacks the `/*` line, or `mongo-backup-s3` holds another key than the one you limited (step 1). [Check the key](s3-bucket.md#check-the-key) outside the cluster: the same error there means the policy is wrong |
| Backup `error`, `no such host` / `connection refused` | `endpointUrl` still holds the example, or has a wrong host, namespace or port |
| Backup `error`, upload or signature errors with `type: s3` | PBM's own advice for some S3-compatible stores: use `type: minio` with the same fields under `minio:` (`endpointUrl` without `http://`, `secure: false` for plain HTTP) |
| Backup stays `requested` or `waiting` | The agent is not ready or another backup or restore runs: the agent's log says which |
| `latestRestorableTime` stays empty | No full backup has completed since `pitr` was enabled (step 4), or `pitr.enabled` is not applied |
| Restore `rejected` | The backup is not `ready`, the `pitr.date` is outside the restorable range, or its format is not `YYYY-MM-DD HH:MM:SS` |
| Test restore: the operator cannot log in to `mongo-restore` after the restore | The system users' Secret was not copied (step 5.2): the restore brought back the original's passwords |
