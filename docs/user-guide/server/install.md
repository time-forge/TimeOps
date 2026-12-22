# Install TimeOps on a server

One script installs TimeOps on a Linux server (amd64 or arm64) with Docker. Docker is installed when it is missing;
Docker from snap is not supported.

> **No stable release yet.** TimeOps is in development: every version on the [Releases](https://github.com/time-forge/TimeOps/releases)
> page is a development version (`v0.1.0-dev.N`), and features can still change or break between them. Use servers you
> can afford to lose, not production.

> **Example values.** `203.0.113.10` stands for your server's address and `v0.1.0-dev.1` for the version you install:
> take the newest one from the [Releases](https://github.com/time-forge/TimeOps/releases) page.

## Install

```bash
curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
sudo sh install.sh --version v0.1.0-dev.1
```

- **`--version` is needed for now.** Without it the script looks for the newest stable release and stops with *no stable
  release found*.
- **Another port than 8080:** add `--port 9000`. Write it down: you give it again on every [update](update.md).

## Right after

1. **Create the first admin**: open `http://203.0.113.10:8080`. If the page does not open, allow the port in your
   provider's firewall.
2. **Save the master key** in a password manager, apart from the server. Without it no backup can be read:

   ```bash
   sudo cat /etc/timeops/master.env
   ```

3. **Use a domain with HTTPS** before you store real credentials; the page is plain HTTP until then:
   [TimeOps on a domain](../docker-apps.md#timeops-on-a-domain).
4. **Close port 8080** once the domain works: [Close the port](#close-the-port).
5. **Let in only your office or VPN** (optional): [a custom rule](../security-rules.md#let-in-only-your-addresses) refuses everyone
   else. If it ever locks you out: [Locked out by a security rule](../security-rules-lockout.md).
6. **The rest of the security checklist** (two-factor, MCP, backups, ways back in): [Run TimeOps securely](hardening.md).

## Close the port

Until you close it, anyone who knows the server's address can still open TimeOps on `http://203.0.113.10:8080`, without
HTTPS and past the proxy.

1. Sign in on the domain (`https://…`) first, so you know it works.
2. In your **provider's firewall** (security group), remove the rule that allows port 8080 (or the port you chose). Keep
   80 and 443 open. `ufw` and `firewalld` on the server do not help: Docker publishes the port past them.
3. From your own computer, check that `http://203.0.113.10:8080` no longer opens and the domain still does.
4. [Change the admin's password](../change-password.md): the first one was sent without HTTPS.

The domain does not need the port: the proxy reaches TimeOps inside Docker. If the domain ever stops working, reach
TimeOps through SSH, then open `http://localhost:8080`:

```bash
ssh -L 8080:127.0.0.1:8080 root@203.0.113.10
```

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
