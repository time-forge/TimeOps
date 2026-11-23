# Back up the TimeOps database

TimeOps keeps everything it knows in **one database**: workspaces, users, servers and their pinned host keys,
clusters and their kubeconfigs, credentials, workspace secrets, applications and their values, environments, runs and
the audit log. Back up that database and you can bring TimeOps back on another machine.

TimeOps has no backup button or command of its own. You do not need one: the database is plain SQLite or PostgreSQL,
and their standard tools take a consistent copy **while TimeOps keeps running**.

What is **not** in the database, and needs no backup:

- the Git cache (`Sources:CacheDirectory`): fetched again on the next run;
- what runs on your clusters: TimeOps does not back up application data (volumes, databases inside the cluster). Use
  the tools made for it, for example CloudNativePG backups ([PostgreSQL walkthrough](walkthroughs/postgres-cnpg.md)),
  ObjectStore's own backups ([ObjectStore backup](walkthroughs/objectstore-backup.md)) or Velero.

> **A backup is readable only with the master key.** TimeOps encrypts credentials, workspace secrets and kubeconfigs;
> the keys that do it (table `data_protection_keys`) are themselves encrypted with the **master key**
> (`Encryption:MasterKey`), which is never in the database. Keep the master key in a password manager and a second
> safe place, **apart from the backups**: without it a restored database starts with no readable secret (TimeOps
> refuses to start with another key). Still encrypt each backup ([Encrypt the backup](#encrypt-the-backup)): it also
> holds users, their password hashes, the audit log and your whole configuration.

| Database | Back up with | Restore with |
|---|---|---|
| SQLite (the default) | `sqlite3 timeops.db "VACUUM INTO 'backup.db'"` | stop TimeOps, put the file back, start |
| PostgreSQL | `pg_dump -Fc` | stop TimeOps, `pg_restore` into an empty database, start |

Which one you run is set by `Database:Provider` (`sqlite` or `postgres`); the connection is `ConnectionStrings:TimeOps`.
With SQLite, the file is the `Data Source` of that connection string (default `timeops.db` in the folder TimeOps runs in).

## SQLite

### The one rule: never copy the file with `cp` while TimeOps runs

TimeOps opens SQLite in **WAL mode**: a change is first appended to `timeops.db-wal` and only later written into
`timeops.db`. While TimeOps runs, the newest changes are often only in the `-wal` file, so a `cp` of `timeops.db`
misses them, and a `cp` of both files while TimeOps writes can give a broken copy.

Let SQLite make the copy instead. `VACUUM INTO` reads the database through SQLite (the main file **and** the `-wal`),
as it was at one instant, and writes one self-contained, compacted file. TimeOps keeps reading and writing meanwhile.

```bash
sqlite3 timeops.db "VACUUM INTO 'timeops-$(date -u +%Y%m%dT%H%M%SZ).db'"
```

- Run it **on the machine that holds the file** (or in a container on that machine that mounts the same volume). WAL
  uses shared memory (`timeops.db-shm`); over a network file system the locking does not hold.
- The target file must not exist yet; `VACUUM INTO` refuses to overwrite.
- You need the `sqlite3` command line tool (3.27 or newer): `apt install sqlite3`, `apk add sqlite`, `brew install
  sqlite`. `sqlite3 timeops.db ".backup 'backup.db'"` works too; `VACUUM INTO` gives a smaller file.

Check the copy:

```bash
sqlite3 timeops-20261123T020000Z.db "PRAGMA integrity_check;"   # ok
```

### On your machine (development)

From the folder TimeOps runs in (with `dotnet run`, that is `backend/Src/TimeOps.Api`):

```bash
sqlite3 timeops.db "VACUUM INTO '$HOME/timeops-backups/timeops-$(date -u +%Y%m%dT%H%M%SZ).db'"
```

### Docker

The TimeOps image includes `sqlite3`: take the copy inside the running container, then copy it out:

```bash
name="timeops-$(date -u +%Y%m%dT%H%M%SZ).db"
docker exec timeops sqlite3 /data/timeops.db "VACUUM INTO '/tmp/$name'"
docker cp "timeops:/tmp/$name" . && docker exec timeops rm "/tmp/$name"
```

`/tmp` keeps the copy off the data volume, so a full volume never holds stale backups. Every night with cron on the
host (`crontab -e`), keeping 14 days, as a script `/usr/local/bin/timeops-backup`:

```bash
#!/bin/sh
set -eu
cd /var/backups/timeops
name="timeops-$(date -u +%Y%m%dT%H%M%SZ).db"
docker exec timeops sqlite3 /data/timeops.db "VACUUM INTO '/tmp/$name'"
docker cp "timeops:/tmp/$name" . && docker exec timeops rm "/tmp/$name"
find . -name 'timeops-*.db' -mtime +14 -delete
```

```cron
0 2 * * * /usr/local/bin/timeops-backup
```

### Kubernetes

With SQLite, TimeOps runs one replica with the database on a `ReadWriteOnce` volume. Such a volume can be mounted by
several pods **on the same node**, so a CronJob that runs next to the TimeOps pod can take the copy:

```yaml
apiVersion: batch/v1
kind: CronJob
metadata: { name: timeops-db-backup, namespace: timeops }
spec:
  schedule: "0 2 * * *"
  concurrencyPolicy: Forbid
  jobTemplate:
    spec:
      ttlSecondsAfterFinished: 86400
      template:
        spec:
          restartPolicy: Never
          affinity:   # same node as TimeOps: the only place the volume and its shared memory are
            podAffinity:
              requiredDuringSchedulingIgnoredDuringExecution:
                - labelSelector: { matchLabels: { app.kubernetes.io/name: timeops } }
                  topologyKey: kubernetes.io/hostname
          containers:
            - name: backup
              image: alpine:3.22
              command: ["sh", "-c"]
              args:
                - apk add -q sqlite &&
                  mkdir -p /data/backups &&
                  sqlite3 /data/timeops.db "VACUUM INTO '/data/backups/timeops-$(date -u +%Y%m%dT%H%M%SZ).db'" &&
                  ls -1t /data/backups/timeops-*.db | tail -n +4 | xargs -r rm --
              volumeMounts: [{ name: data, mountPath: /data }]
          volumes:
            - name: data
              persistentVolumeClaim: { claimName: timeops-data }
```

This keeps the newest 3 copies **on the same volume**: they protect against a bad change, not against losing the
volume. Take them off the cluster (`kubectl cp`, or upload them to an S3 bucket on another storage).

**Upload to S3, encrypted:** `deploy/k8s/timeops-backup.yaml` is a ready CronJob that takes the copy, encrypts it
with age and uploads it to a bucket, with a write-only key and retention on the bucket. Step by step with ObjectStore
as the storage: [Back up TimeOps to ObjectStore](walkthroughs/timeops-backup-objectstore.md).

The TimeOps image has `sqlite3` too, so `kubectl -n timeops exec deploy/timeops -- sqlite3 /data/timeops.db "VACUUM INTO
'/tmp/backup.db'"` followed by `kubectl cp timeops/<pod>:/tmp/backup.db ./backup.db` works for a copy by hand.

> Tested on 2026-11-23: the SQLite commands against a development database, and the Docker commands against the
> image built from `deploy/docker/Dockerfile`. The volume `timeops-data`, the namespace and the pod label above are
> those of `deploy/k8s/timeops.yaml`; the Kubernetes examples are not tested on a cluster yet.

### Continuous backup with Litestream (optional)

A nightly copy loses up to a day of changes. [Litestream](https://litestream.io) runs next to TimeOps (a sidecar
container, or a service on the same machine), streams every change of the `-wal` to S3-compatible storage within
seconds, and restores with one command (`litestream restore`). Point it at the `Data Source` file. It is not part of
TimeOps and not tested with it yet.

## PostgreSQL

```bash
pg_dump -Fc --no-owner -h <host> -U <user> -d timeops -f timeops-$(date -u +%Y%m%dT%H%M%SZ).dump
```

`pg_dump` takes a consistent snapshot while TimeOps runs. `-Fc` is the compressed custom format that `pg_restore`
reads. List what is in a dump without restoring it: `pg_restore -l timeops-….dump`.

If the database runs on Kubernetes with **CloudNativePG**, prefer its own backups (`ScheduledBackup` to S3, with
point-in-time recovery): [PostgreSQL walkthrough](walkthroughs/postgres-cnpg.md).

## Encrypt the backup

The key ring in a backup is encrypted with the master key, but the rest of the database is not (users and password
hashes, audit log, configuration): encrypt each backup before it leaves the machine. With [age](https://age-encryption.org)
(`apt install age`, `brew install age`):

```bash
age-keygen -o timeops-backup.key          # once; keep this file apart from the backups (a password manager)
age -r "$(age-keygen -y timeops-backup.key)" -o timeops-….db.age timeops-….db && rm timeops-….db
age -d -i timeops-backup.key -o timeops-….db timeops-….db.age           # to restore
```

`gpg --symmetric` works too. Without the age key, the backup is useless: keep the key in a second place.

## Restore

A restore puts TimeOps back to the instant of the backup. Restore into the **same or a newer** TimeOps version: on
start, TimeOps applies the migrations the backup lacks; an older version does not know the newer tables.

Start the restored database with **the master key it was used with** (`Encryption:MasterKey` /
`Encryption:MasterKeyFile`). With another key TimeOps stops at start and names both key ids; a backup from before the
master key existed (plain key ring) is protected with the configured key on its first start.

### SQLite

1. **Stop TimeOps** (`docker stop timeops`, scale the Deployment to 0, or stop `dotnet run`).
2. **Move the current files aside**, all three of them; a leftover `-wal` would be replayed into the restored file:

   ```bash
   mkdir before-restore && mv timeops.db timeops.db-wal timeops.db-shm before-restore/ 2>/dev/null
   ```

3. **Put the backup in place** under the name of the `Data Source`:

   ```bash
   cp timeops-20261123T020000Z.db timeops.db
   sqlite3 timeops.db "PRAGMA integrity_check;"   # ok
   ```

4. **Start TimeOps** and sign in. Delete `before-restore/` once everything is checked.

### PostgreSQL

1. **Stop TimeOps.**
2. Restore into an **empty** database (rename the old one to keep it):

   ```bash
   psql -h <host> -U <admin> -d postgres -c 'ALTER DATABASE timeops RENAME TO timeops_before_restore;'
   psql -h <host> -U <admin> -d postgres -c 'CREATE DATABASE timeops OWNER <user>;'
   pg_restore --no-owner -h <host> -U <user> -d timeops timeops-20261123T020000Z.dump
   ```

3. **Start TimeOps.**

### Kubernetes

The restore cannot run inside the TimeOps pod: TimeOps must be stopped, and stopping it removes that pod. Stop it,
restore with a temporary pod, then start it again.

**PostgreSQL:** scale TimeOps to 0, run the [PostgreSQL](#postgresql-1) steps from anywhere that reaches the database
(`kubectl port-forward`, or a pod in the cluster), scale back to 1:

```bash
kubectl -n timeops scale deploy/timeops --replicas=0
# … pg_restore into an empty database …
kubectl -n timeops scale deploy/timeops --replicas=1
```

**SQLite:** the database file is on the volume `timeops-data`.

1. **Stop TimeOps** and wait until its pod is gone. Only then is the `ReadWriteOnce` volume free for another pod (on
   any node):

   ```bash
   kubectl -n timeops scale deploy/timeops --replicas=0
   kubectl -n timeops wait --for=delete pod -l app.kubernetes.io/name=timeops --timeout=120s
   ```

2. **Start a temporary pod** that mounts the volume:

   ```yaml
   # timeops-restore.yaml
   apiVersion: v1
   kind: Pod
   metadata: { name: timeops-restore, namespace: timeops }
   spec:
     restartPolicy: Never
     containers:
       - name: restore
         image: alpine:3.22
         command: ["sh", "-c", "apk add -q sqlite && sleep 3600"]
         volumeMounts: [{ name: data, mountPath: /data }]
     volumes:
       - name: data
         persistentVolumeClaim: { claimName: timeops-data }
   ```

   ```bash
   kubectl apply -f timeops-restore.yaml
   kubectl -n timeops wait --for=condition=Ready pod/timeops-restore --timeout=120s
   ```

3. **Move the current files aside** (all three: a leftover `-wal` would be replayed into the restored file):

   ```bash
   kubectl -n timeops exec timeops-restore -- sh -c \
     'mkdir -p /data/before-restore && mv /data/timeops.db /data/timeops.db-wal /data/timeops.db-shm /data/before-restore/ 2>/dev/null; ls -la /data'
   ```

4. **Put the backup in place** as `/data/timeops.db`, from your machine (decrypt it first, see
   [Encrypt the backup](#encrypt-the-backup)):

   ```bash
   kubectl -n timeops cp timeops-20261123T020000Z.db timeops-restore:/data/timeops.db
   ```

   or, when the backup is in a bucket, download it in the pod from a presigned URL (it is a credential: let it expire):

   ```bash
   kubectl -n timeops exec timeops-restore -- wget -q -O /data/timeops.db 'https://…/timeops-20261123T020000Z.db?X-Amz-…'
   ```

   A backup taken by the [CronJob](#kubernetes) is already on the volume:
   `kubectl -n timeops exec timeops-restore -- cp /data/backups/timeops-20261123T020000Z.db /data/timeops.db`.

5. **Check it**, then remove the temporary pod:

   ```bash
   kubectl -n timeops exec timeops-restore -- sqlite3 /data/timeops.db "PRAGMA integrity_check;"   # ok
   kubectl -n timeops delete pod timeops-restore
   ```

   The files must be readable and writable by the user TimeOps runs as. If its pod runs as non-root (`runAsUser`),
   run `chown <uid>:<gid> /data/timeops.db` in the temporary pod before deleting it.

6. **Start TimeOps** and sign in:

   ```bash
   kubectl -n timeops scale deploy/timeops --replicas=1
   ```

   Delete `/data/before-restore/` once everything is checked (the same temporary pod, or `kubectl exec` into TimeOps
   if its image has a shell).

**A new cluster, or a volume that is gone:** create the volume `timeops-data` first, then follow steps 2–6 (step 3
finds nothing to move).

> With SQLite, the TimeOps Deployment must use `strategy: Recreate`: a rolling update would start a second pod on the
> same database file, and the new pod cannot attach a `ReadWriteOnce` volume the old one still holds on another
> node (`deploy/k8s/timeops.yaml` does). These Kubernetes steps are not tested on a cluster yet.

### After a restore

TimeOps now believes what was true at the backup's instant. Your servers and clusters did not go back in time:

- **Changes made after the backup are gone from TimeOps**: applications created or applied, secrets edited,
  credentials rotated, users added. Objects TimeOps installed after the backup are still in the clusters; TimeOps no
  longer knows them. Apply each application again (**Plan** shows the difference) and enter changed secrets again.
- **Runs**: a run that was running at the backup is marked `interrupted` once its lease has expired. A run that was
  **queued** at the backup **starts on the first start after the restore**. If that is not wanted, look at **Runs**
  right after the start.
- **Users** sign in with the passwords they had at the backup.

## When something fails

| Symptom | Likely cause |
|---|---|
| `Error: stepping, output file already exists` | `VACUUM INTO` never overwrites: pick a new name (the timestamp does it) |
| `Error: database is locked` | Another long write held the lock longer than the default wait: run it again, or add `.timeout 30000` (`sqlite3 -cmd ".timeout 30000" timeops.db "VACUUM INTO …"`) |
| `Error: unable to open database file` | Wrong path, or the volume is not mounted in this container |
| The copy misses the latest changes | It was taken with `cp`, not `VACUUM INTO` / `.backup` |
| After a restore, credentials and secrets show as unreadable | The backup was taken from another installation, or `data_protection_keys` was emptied: restore a complete backup of this installation |
| TimeOps stops at start: `… protected with master key <id>, but the configured Encryption:MasterKey is <id>` | The database was used with another master key: configure that one (the ids tell which) |
| TimeOps stops at start: `Encryption:MasterKey is required` | No master key configured: set the one this database was used with |
| TimeOps fails on start after a restore with a migration error | The backup is from a newer TimeOps version: run that version |
| `pg_restore: error: … already exists` | The target database is not empty: restore into a new database (step 2) |
