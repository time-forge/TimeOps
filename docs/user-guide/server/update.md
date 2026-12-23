# Update TimeOps on a server

Run the install script again. It backs up the database, replaces the container and keeps your data and master key.
TimeOps is away for a moment; your deployed apps keep running. TimeOps does not announce new versions on a server:
look at the [Releases](https://github.com/time-forge/TimeOps/releases) page.

The version TimeOps runs is at the bottom of the sidebar; click it to open its release notes. After an update, reload
the page to see the new one.

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
sudo sh install.sh --version v0.1.0-dev.2    # the version you update to
```

- **`--version` is needed for now:** there is no stable release yet, and without it the script stops with *no stable
  release found*.
- **Read the release notes first.** Development versions can change or break features.
- **Installed on another port?** Give it again (`--port 9000`). Without it TimeOps moves to port 8080.
- **Connected TimeOps to an IPv6 network?** The new container is not on it. Connect it again:
  `sudo docker network connect timeops-ipv6 timeops`
  ([why](troubleshooting.md#network-is-unreachable-when-adding-a-server-by-ipv6)).

The backup is made only while TimeOps runs. It is `/data/backups/timeops-<time>.db` in the volume `timeops-data`.

On Kubernetes: [change the image tag and apply again](../../releases.md#run-on-kubernetes); if your file still sets
`ASPNETCORE_FORWARDEDHEADERS_ENABLED`, [replace it](../../releases.md#behind-a-proxy) as well.

## Go back to the previous version

An older version may not read a database that a newer one has changed, so put the backup back as well. **Everything
changed in TimeOps since the update is lost.**

1. Find the backup made by the update:

   ```bash
   sudo docker exec timeops ls -l /data/backups
   ```

2. Stop TimeOps, move the current database aside and put the backup in its place. Set the file name from step 1 and
   the version you go back to (without the `v`):

   ```bash
   BACKUP=timeops-20260102T030405Z.db
   OLD=0.1.0-dev.1

   sudo docker stop timeops
   sudo docker run --rm -v timeops-data:/data -e BACKUP="$BACKUP" --entrypoint sh ghcr.io/time-forge/timeops:"$OLD" -c '
     set -e
     test -f "/data/backups/$BACKUP"
     aside=/data/before-restore-$(date -u +%Y%m%dT%H%M%SZ)
     mkdir "$aside"
     for f in timeops.db timeops.db-wal timeops.db-shm; do
       if [ -e "/data/$f" ]; then mv "/data/$f" "$aside/"; fi
     done
     cp "/data/backups/$BACKUP" /data/timeops.db'
   ```

3. Install that version (with your `--port`, if you use one):

   ```bash
   sudo sh install.sh --version "v$OLD"
   ```

More about backups and restores: [Back up the TimeOps database](../backup.md).
