# Walkthrough: back up TimeOps to S3 storage

One option for [backing up the TimeOps database](../backup.md): a nightly Kubernetes CronJob takes a consistent copy
of the SQLite database, encrypts it with [age](https://age-encryption.org) and uploads it to a bucket on
any S3-compatible storage. Manifest: `deploy/k8s/timeops-backup.yaml`.

Not tested on a cluster yet: the manifest passes schema validation (kubeconform `-strict`), and each command was
checked on its own ([Back up the TimeOps database](../backup.md) for `VACUUM INTO`).

> **Example values.** TimeOps installed from `deploy/k8s/timeops.yaml` (namespace `timeops`, volume `timeops-data`).
> S3 endpoint `https://s3.example.com`, region `us-east-1`, bucket `timeops-backups`, prefix `timeops/`: replace the
> endpoint and the region with those of your storage.

| Step | What |
|---|---|
| 1. Bucket and key | a bucket, a key that can only write to it, retention |
| 2. Secret | the key in the `timeops` namespace |
| 3. Encryption key | an age key pair; the private half stays off the cluster |
| 4. The manifest | what to replace in `timeops-backup.yaml` |
| 5. Apply and test | a first run by hand |
| 6. Restore | download, decrypt, put back |

## How it works

| Container | Image | Does |
|---|---|---|
| `snapshot` (init) | the TimeOps image, as its user (uid 1654) | `VACUUM INTO` a copy in an `emptyDir` while TimeOps keeps running, then `PRAGMA integrity_check` |
| `upload` | `alpine` (+ `age`, `aws-cli`) | encrypts the copy, deletes the plaintext, uploads `timeops/timeops-<UTC time>.db.age` |

- The job runs **on the TimeOps node** (pod affinity): a `ReadWriteOnce` volume and SQLite's shared memory are only
  there. The TimeOps image is already on that node, so the init container starts without a pull; it only uses the
  image's `sqlite3`, so its tag need not match the running TimeOps (it must exist in the registry).
- The plaintext copy lives only in the pod's `emptyDir` and goes with the pod. The data volume is not mounted in the
  container that talks to the network.
- The job never deletes: retention is a lifecycle rule on the bucket.

## 1. Bucket and key

[A bucket and a key for backups](s3-bucket.md) explains the general steps. This job needs less than the other backups:
its key only writes.

1. Create the bucket `timeops-backups`, private.
2. Create an access key for this job only, with this policy on its user:

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Sid": "TimeOpsBackupWrite",
         "Effect": "Allow",
         "Action": ["s3:PutObject", "s3:AbortMultipartUpload"],
         "Resource": "arn:aws:s3:::timeops-backups/timeops/*"
       }
     ]
   }
   ```

   The key can add files under `timeops/` and nothing else: it cannot list, read or delete. Whoever steals it from the
   cluster cannot read the older backups or delete them.
3. Add a **lifecycle rule** to the bucket: prefix `timeops/`, delete objects **30 days** after they were written. The
   job itself never deletes.
4. Turn on **versioning**. A write-only key can still write over a backup whose name it knows; with versioning the
   earlier version stays. Let the lifecycle rule delete noncurrent versions too, or they pile up.

**Your storage has no write-only keys?** Use a key limited to this one bucket. The job works the same, but a stolen key
can then read and delete the backups: versioning (step 4) matters more, and the encryption of step 3 below keeps what it
reads useless. Never use the storage's root or administrator key.

## 2. Secret

```bash
kubectl -n timeops create secret generic timeops-backup-s3 \
  --from-literal=AWS_ACCESS_KEY_ID='<access key id>' \
  --from-literal=AWS_SECRET_ACCESS_KEY='<secret key>'
```

Created with a command, so the key never sits in a file or in Git.

## 3. Encryption key

TimeOps' key ring in the backup is already encrypted with the master key, but the rest of the database is not (users
and password hashes, the audit log, your whole configuration): the backup is encrypted again before it leaves the
node. Once, on your machine (`brew install age`, `apt install age`):

```bash
age-keygen -o timeops-backup.key
# Public key: age1...
```

| Part | Where it goes |
|---|---|
| `age1…` (public key) | the manifest (`AGE_RECIPIENT`): it only encrypts, it is not a secret |
| `timeops-backup.key` (private key) | a password manager, and a second safe place. **Never in the cluster or in Git.** Without it every backup is useless |

## 4. The manifest

In `deploy/k8s/timeops-backup.yaml`:

| Line | Replace with | Needed |
|---|---|---|
| `AGE_RECIPIENT: age1REPLACE_WITH_YOUR_PUBLIC_KEY` | your `age1…` public key (step 3) | **Yes**: left as is, `age` fails and the job fails |
| `S3_BUCKET: timeops-backups` | your bucket | if different |
| `S3_PREFIX: timeops/` | another folder (then also in the policy and the lifecycle rule) | if different |
| `S3_ENDPOINT: https://s3.example.com` | your storage's endpoint (next section) | **Yes** |
| `AWS_DEFAULT_REGION: us-east-1` | your storage's region | if different |
| `image: ghcr.io/time-forge/timeops:<version>` | the tag of your `timeops.yaml` (saves a second image on the node) | **Yes**, and again when you upgrade TimeOps |
| `schedule: "0 2 * * *"` | when to back up (cron, the cluster's time zone, usually UTC) | optional |

`claimName: timeops-data` and the label `app.kubernetes.io/name: timeops` match `deploy/k8s/timeops.yaml`; change
them only if your installation differs.

### The endpoint: in the cluster or outside

| Storage | `S3_ENDPOINT` | What to know |
|---|---|---|
| At a provider or on another server | its URL, e.g. `https://s3.example.com` | The off-site copy: it survives losing the cluster. Behind Cloudflare, see [its limits](s3-bucket.md#behind-cloudflare); `aws s3 cp` already uploads in 8 MB parts |
| In the same cluster | `http://<service>.<namespace>.svc.cluster.local:<port>` | Fast, no internet traffic, but not off-site (see [Good to know](#good-to-know)). Use this address rather than the storage's public domain, which sends the data out of the cluster and back |

## 5. Apply and test

```bash
kubectl apply -f deploy/k8s/timeops-backup.yaml
kubectl -n timeops create job --from=cronjob/timeops-db-backup timeops-db-backup-test
kubectl -n timeops logs -f job/timeops-db-backup-test -c snapshot   # the copy, integrity ok
kubectl -n timeops logs -f job/timeops-db-backup-test -c upload     # uploaded s3://timeops-backups/timeops/…
kubectl -n timeops delete job timeops-db-backup-test
```

The upload key cannot list, so check the bucket in your storage's web UI, or with a key that can read it: `timeops/timeops-<UTC time>.db.age` is
there. After that the CronJob runs every night; `kubectl -n timeops get jobs` shows the last three runs.

**Watch it.** A backup that silently stops is worse than none. At least look at the jobs after an upgrade; better,
alert on a failed job or on no new object in the bucket for more than a day.

## 6. Restore

1. **Download** the backup from your storage's web UI, or with a key that can read the bucket (not the upload key):

   ```bash
   aws --endpoint-url https://s3.example.com s3 cp s3://timeops-backups/timeops/timeops-20261124T020000Z.db.age .
   ```

2. **Decrypt** it on your machine with the private key:

   ```bash
   age -d -i timeops-backup.key -o timeops-20261124T020000Z.db timeops-20261124T020000Z.db.age
   sqlite3 timeops-20261124T020000Z.db "PRAGMA integrity_check;"   # ok
   ```

3. **Put it back**: [Back up the TimeOps database → Restore → Kubernetes](../backup.md#kubernetes-1), SQLite steps
   (stop TimeOps, temporary pod, move the old files aside, `kubectl cp` the decrypted file to `/data/timeops.db`,
   `chown 1654:1654`, start TimeOps).

Restore into the same or a newer TimeOps version than the one that was running when the backup was taken, and with
**the same master key** (`Encryption:MasterKey`, the Secret `timeops-master-key`): with another one TimeOps stops at
start and names both key ids. A restore needs three things kept apart from the cluster: the backup, the age private
key and the master key.

**Test a restore** every few months, on another cluster or a local `docker run` of the image with the file as
`/data/timeops.db`: a backup never restored is not yet a backup.

## Good to know

- **Same node, same disk.** Storage in the same cluster usually sits on the same node and disk as TimeOps (always with
  k3s `local-path` on one node): it protects against mistakes, not against losing the node. Keep a second copy
  elsewhere: a second CronJob to storage at another site or provider, or your storage's own replication.
- **How much is lost.** A nightly job loses up to a day of changes. For seconds, see Litestream in
  [Back up the TimeOps database](../backup.md#continuous-backup-with-litestream-optional).
- **Upgrading TimeOps.** Change the image tag in both `timeops.yaml` and `timeops-backup.yaml`, and take a backup by
  hand first (step 5's command).

## When something fails

| Symptom | Likely cause |
|---|---|
| Job pod `Pending` | No node with a TimeOps pod (TimeOps stopped or scaled to 0): the pod affinity has nowhere to go |
| `snapshot`: `ImagePullBackOff` | The image tag does not exist in the registry: use the tag of `timeops.yaml` |
| `snapshot`: `unable to open database file` | Wrong `claimName`, or TimeOps uses PostgreSQL (then use `pg_dump`, [backup guide](../backup.md#postgresql)) |
| `snapshot`: `database is locked` | A long write held the lock past 30 s: the job retries (`backoffLimit: 2`) |
| `upload`: `age: error: … recipient` | `AGE_RECIPIENT` still holds the placeholder or is not a valid `age1…` key |
| `upload`: `AccessDenied` | The key may not write there: its policy is missing, or names another bucket or prefix |
| `upload`: `InvalidAccessKeyId` / `SignatureDoesNotMatch` | Wrong key in the Secret, or the key is disabled; recreate the Secret |
| `upload`: `Could not connect to the endpoint URL` | `S3_ENDPOINT` still holds the example, or has a wrong host, namespace or port |
| `upload`: `403` with an HTML page | Through Cloudflare: Bot Fight Mode / WAF / Access blocks the CLI on the S3 hostname |
| `upload`: `apk` errors | The node has no internet access: use an image with `age` and `aws-cli` built in |
