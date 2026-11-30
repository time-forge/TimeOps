# Walkthrough: MongoDB with the Percona Operator

Run MongoDB on a TimeOps cluster with the **Percona Operator for MongoDB** (PSMDB): install the operator once, then
create one `PerconaServerMongoDB` object per database. Same pattern as
[PostgreSQL with CloudNativePG](postgres-cnpg.md).

> **Status.** Written against operator chart `psmdb-operator` `1.23.2` (operator 1.23.1, Percona Server for MongoDB
> 8.0.32-14); the manifests were checked with `helm template` and the chart's CRDs. Tested on k3s on 2026-11-30: one
> member, backups to ObjectStore turned on from the start, `app` user connecting from the pod shell.

> **Example values.** One shared MongoDB named `mongo` in namespace `mongo` (file `databases/mongo.yaml` of your
> GitOps repository), first database and user `app`. Applications stay in their own namespaces and connect to
> `mongo-rs0.mongo.svc`.

## Why this operator

| Option | Use it for |
|---|---|
| **Percona Operator for MongoDB** (this page) | Self-hosted MongoDB on Kubernetes: replica sets, failover, sharding, TLS, backups to S3 (Percona Backup for MongoDB). Operator Apache 2.0; the database is Percona Server for MongoDB, a drop-in MongoDB Community build (same drivers and `mongosh`) |
| MongoDB's own operators | The Community operator has no sharding and weak backups; the Enterprise one needs a licence |
| MongoDB Atlas / a cloud service | When you run in a cloud: the provider does backups and HA |
| A plain StatefulSet / Deployment | Dev and tests only: no backups, no failover |
| Bitnami MongoDB chart | **Avoid**: since August 2025 its free images are frozen (`bitnamilegacy`, no security fixes) |
| Percona Everest | Not needed: a UI and API on top of these operators, which TimeOps already is |

You install only the operator. It pulls the database image (`percona/percona-server-mongodb`) itself when you create
a `PerconaServerMongoDB`. Percona's `psmdb-db` chart only renders that one object; this page writes it as Plain YAML
instead, so every field is visible.

## 1. Install the operator (once per cluster)

**Applications → New application**:

| Field | Value |
|---|---|
| Cluster | your cluster |
| Name | `psmdb` |
| Namespace | `psmdb-system` |
| Source | **Helm repository** |
| Repository URL | `https://percona.github.io/percona-helm-charts` |
| Chart | `psmdb-operator` |
| Version | `1.23.2` (pin it; newer versions: `https://percona.github.io/percona-helm-charts/index.yaml`) |

Values:

```yaml
watchAllNamespaces: true   # manage databases in every namespace, like CloudNativePG
```

**Create application** → **Plan** → **Apply**. It installs 4 CRDs (`PerconaServerMongoDB`, `…Backup`, `…Restore`,
`…ClusterSync`), the operator Deployment, a ServiceAccount and a ClusterRole with its binding. Wait until the operator
pod (`psmdb-psmdb-operator-…`) is `Running 1/1` before creating databases.

- Without `watchAllNamespaces: true` the operator only watches its own namespace (`psmdb-system`), and databases in
  `mongo` are silently ignored.
- Uninstalling `psmdb` never deletes the CRDs (TimeOps never prunes CRDs), so existing databases keep running. Without
  the operator they are no longer managed, though.

## 2. Store the password

**Secrets → New secret**: `MONGO_APP_PASSWORD`, a long random value (letters and digits only keeps connection strings
simple). It is stored encrypted and never shown again.

## 3. Create the database

**Applications → New application**:

| Field | Value |
|---|---|
| Name | `mongo` |
| Namespace | `mongo` (created when missing) |
| Source | **Plain YAML** |
| Secret groups | the group holding `MONGO_APP_PASSWORD` (`default`); with backups, also `MONGO_BACKUP_S3_KEY_ID` and `MONGO_BACKUP_S3_SECRET` |

Manifests (the commented parts turn on backups; see "Backups" below):

```yaml
# The application user's password. TimeOps fills it from the workspace secret at apply time;
# the stored YAML and the run history only hold the reference.
apiVersion: v1
kind: Secret
metadata:
  name: mongo-app-user
type: Opaque
stringData:
  password: ${{ secrets.MONGO_APP_PASSWORD }}
---
# Backups to ObjectStore: the bucket's key (page "MongoDB backups to ObjectStore", step 1 creates the bucket,
# the key and the two workspace secrets). Uncomment the lines below (not these two) together with the backup lines
# further down.

# apiVersion: v1
# kind: Secret
# metadata:
#   name: mongo-backup-s3
# type: Opaque
# stringData:
#   AWS_ACCESS_KEY_ID: ${{ secrets.MONGO_BACKUP_S3_KEY_ID }}
#   AWS_SECRET_ACCESS_KEY: ${{ secrets.MONGO_BACKUP_S3_SECRET }}
# ---
apiVersion: psmdb.percona.com/v1
kind: PerconaServerMongoDB
metadata:
  name: mongo
  finalizers:
    - percona.com/delete-psmdb-pods-in-order
spec:
  crVersion: 1.23.1                             # the operator version
  image: percona/percona-server-mongodb:8.0.32-14
  upgradeOptions:
    apply: disabled                             # no automatic version changes; you change `image`
  unsafeFlags:
    replsetSize: true                           # allows size 1; remove with size 3
  secrets:
    users: mongo-secrets                        # system users (admin, backup, monitor); generated by the operator
  users:
    - name: app
      db: app                                   # authentication database
      passwordSecretRef:
        name: mongo-app-user
        key: password
      roles:
        - name: readWrite
          db: app
  replsets:
    - name: rs0
      size: 1                                   # 3 = production, one member per node
      resources:
        requests:
          cpu: 300m
          memory: 1Gi
        limits:
          memory: 1Gi
      volumeSpec:
        persistentVolumeClaim:
          resources:
            requests:
              storage: 10Gi                     # per member; k3s uses the local-path storage class
  sharding:
    enabled: false
  # Backups to ObjectStore: uncomment the mongo-backup-s3 Secret at the top, set enabled to true and
  # uncomment storages, pitr and tasks.
  backup:
    enabled: false                              # backups off; true alone is not enough
    image: percona/percona-backup-mongodb:2.15.0  # required by the CRD even when backups are off
    # storages:
    #   objectstore:
    #     type: s3
    #     main: true                            # the oplog goes to the main storage
    #     s3:
    #       bucket: mongo-backups
    #       prefix: mongo                       # a folder per database
    #       region: us-east-1
    #       endpointUrl: http://objectstore-s3.objectstore.svc.cluster.local:9000
    #       forcePathStyle: true
    #       credentialsSecret: mongo-backup-s3
    # pitr:
    #   enabled: true                           # point-in-time restore (oplog every 10 minutes)
    # tasks:
    #   - name: nightly
    #     enabled: true
    #     schedule: "0 2 * * *"                 # 02:00 UTC every day
    #     type: logical
    #     storageName: objectstore
    #     retention:
    #       type: count
    #       count: 7                            # keep the last 7 nightly backups
    #       deleteFromStorage: true
```

**Plan** → **Apply**.

**Backups.** To back up to ObjectStore from the start:

1. Do step 1 of [MongoDB backups to ObjectStore](mongodb-psmdb-backup.md): the bucket `mongo-backups`, a key limited to
   it, and the workspace secrets `MONGO_BACKUP_S3_KEY_ID` and `MONGO_BACKUP_S3_SECRET`.
2. In the manifest above, uncomment the `mongo-backup-s3` Secret, set `backup.enabled: true` and uncomment
   `storages`, `pitr` and `tasks`. Uncomment by removing `# ` only, so the indentation stays.
3. Attach the group holding the two backup secrets too.

Then continue with step 4 of that page (a first backup, checks). `enabled: true` alone takes no backup: the agent also
needs a storage (where) and a task (when). And the Secret must come with it: while a storage names a Secret that does
not exist, the operator stops at the backup settings, the database stays in `error` and the `app` user is never
created (`Authentication failed`). Turning backups on later works too (that page, steps 1–3); it costs one restart of
the pods.

> TimeOps reports the application healthy as soon as the `PerconaServerMongoDB` object is applied; it does not read
> the operator's status yet. Check the pods (step 4).

## 4. What you get

After a minute or two, in namespace `mongo`:

| Object | Name | Purpose |
|---|---|---|
| Pod | `mongo-rs0-0` | MongoDB (one per member: `-0`, `-1`, `-2` with size 3) |
| Service | `mongo-rs0` | Headless Service of the replica set. Applications connect to `mongo-rs0.mongo.svc` with `replicaSet=rs0` |
| Secret | `mongo-app-user` | Your application user's password (from step 3) |
| Secret | `mongo-secrets` | Generated by the operator: system users (`MONGODB_DATABASE_ADMIN_USER` / `_PASSWORD`, …). Not for applications |
| PVC | `mongod-data-mongo-rs0-0` | The data |

Ready when `mongo-rs0-0` is `Running` with all containers ready (cluster → **Workloads → Pods**, or the
application's resource tree). With kubectl, `kubectl -n mongo get psmdb` shows the operator's own view in the
`STATUS` column: `initializing`, then `ready` (`error` means look at the operator pod's logs).

## 5. Connect

### From TimeOps (no setup)

Pod `mongo-rs0-0`, container `mongod` → **Shell**:

```bash
mongosh "mongodb://app@127.0.0.1:27017/app?authSource=app"   # asks for MONGO_APP_PASSWORD
```

```js
db.runCommand({ ping: 1 })
db.items.insertOne({ hello: "world" })
```

### From your computer

TimeOps has no port forward yet; use Lens (pod `mongo-rs0-0` → Ports → `27017` → **Forward**) or kubectl:

```bash
kubectl -n mongo port-forward pod/mongo-rs0-0 27017:27017
```

Connect with **`directConnection=true`**. Without it the driver asks the replica set for its members and tries to
reach their in-cluster names (`mongo-rs0-0.mongo-rs0.mongo.svc…`), which your computer cannot resolve:

```bash
mongosh "mongodb://app@127.0.0.1:27017/app?authSource=app&directConnection=true"
```

MongoDB Compass and DBeaver take the same connection string. With size 3, forward the pod that is primary
(`rs.status()` in the shell shows it), or writes fail.

## 6. Use it from an application

The application runs in its own namespace, so it cannot read the database's Secrets (Secrets are per namespace). Give
it the password from the same TimeOps secret instead, and the host with its namespace:

```yaml
# values of the application (chart side: put the URI in the chart's Secret, read it with secretKeyRef)
mongodb:
  uri: mongodb://app:${{ secrets.MONGO_APP_PASSWORD }}@mongo-rs0.mongo.svc.cluster.local:27017/app?replicaSet=rs0&authSource=app
```

Attach the secret group holding `MONGO_APP_PASSWORD` to the application. One TimeOps secret feeds both sides: the
database's user Secret (step 3) and the application's connection string. Never write the password into the
connection string of a committed file.

## Production checklist

The operator is production grade (GA since 2019, used in production widely, commercial support from Percona). The
setup above is a single member for a start; for production:

| Item | Why |
|---|---|
| **`size: 3` on 3 nodes**, remove `unsafeFlags.replsetSize` | MongoDB needs a majority to elect a primary. One member, or 3 members on one node, loses the database with the node |
| **Backups on** (`spec.backup`, Percona Backup for MongoDB to S3: [MongoDB backups to ObjectStore](mongodb-psmdb-backup.md)) and **one test restore** | A replica set copies a mistaken delete to every member; it is not a backup |
| **Storage that survives a node** (Longhorn, cloud disks) | k3s `local-path` ties the data to one node |
| **Pinned versions** (operator chart, `crVersion`, `image`), release notes read before upgrading | An operator upgrade can restart the members one by one |
| **Resources and disk watched** | A full disk is the most common MongoDB outage |
| **Credentials only in Secrets** (`${{ secrets.… }}`) | Not in YAML or connection strings in Git |

## Good to know

- **Password changes.** Change `MONGO_APP_PASSWORD` and apply both the database and the applications using it; the
  operator updates the user from `mongo-app-user`.
- **Uninstalling `mongo`** removes the `PerconaServerMongoDB` and its pods, but the operator keeps the PVCs by default
  (only the `percona.com/delete-psmdb-pvc` finalizer deletes them). Creating `mongo` again in the same namespace picks
  up the old data; delete the PVCs (cluster → **Storage**) for a clean start. Back up before uninstalling anyway
  ([MongoDB backups to ObjectStore](mongodb-psmdb-backup.md)).
- **TLS.** The operator creates certificates itself (or uses cert-manager when installed); in-cluster clients can
  connect without TLS by default. Do not expose MongoDB outside the cluster without TLS.
- **A web UI** (mongo-express) is not part of the operator; deploy one as its own application when needed and keep it
  off the internet.
