# Install TimeOps on a server

One script installs TimeOps on a Linux server (amd64 or arm64) with Docker. Docker is installed when it is missing;
Docker from snap is not supported.

> **Example values.** `203.0.113.10` stands for your server's address and `v0.2.0` for the version you install.

## Install

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
sudo sh install.sh                     # the newest stable release
sudo sh install.sh --version v0.2.0    # or a given one, pre-releases too
sudo sh install.sh --port 9000         # or another port than 8080
```

Versions are on the [Releases](https://github.com/time-forge/TimeOps/releases) page. With another port than 8080,
write it down: you give it again on every [update](update.md).

## Right after

1. **Create the first admin**: open `http://203.0.113.10:8080`. Do it at once: until an admin exists, whoever opens
   the page becomes the system admin. If the page does not open, allow the port in your provider's firewall.
2. **Save the master key** in a password manager, apart from the server. Without it no backup can be read:

   ```bash
   sudo cat /etc/timeops/master.env
   ```

3. **Use a domain with HTTPS** before you store real credentials; the page is plain HTTP until then:
   [TimeOps on a domain](../docker-apps.md#timeops-on-a-domain).

## What is where

| What | Where |
|---|---|
| Database and its backups | Docker volume `timeops-data` (`/data` in the container) |
| Master key | `/etc/timeops/master.env` |
| Compose file | `/opt/timeops/compose.yaml`; written again by every update, do not edit it |

## Uninstall

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/uninstall.sh -o uninstall.sh
sudo sh uninstall.sh            # removes the container; keeps the data and the master key
sudo sh uninstall.sh --purge    # deletes the data and the master key too (asks first)
```

Both leave Docker, the proxy and the apps TimeOps deployed running. Uninstall those from TimeOps **first** if you do
not want them: a new TimeOps with an empty database does not know them, and they keep their ports
([Troubleshooting](troubleshooting.md)).
