# Troubleshooting TimeOps on a server

A server that TimeOps manages fails to connect because it is old: see [Servers: requirements](../servers.md).

> **Example values.** `203.0.113.10` and `2001:db8::10` stand for your server's IPv4 and IPv6 addresses.

## "Network is unreachable" when adding a server by IPv6

**Test connection** fails, but `ssh ubuntu@2001:db8::10` works on the machine TimeOps runs on. TimeOps runs in a
container, and its Docker network has only IPv4.

**The server has an IPv4 address too:** use it in **Host / IP address**. Nothing else to do.

**The server has only IPv6:** connect TimeOps to a Docker network with IPv6. On the machine TimeOps runs on (Docker 27
or newer):

1. Create the network, once:

   ```bash
   sudo docker network create --ipv6 timeops-ipv6
   ```

2. Check that it reaches the server's SSH port. It must say `open`:

   ```bash
   sudo docker run --rm --network timeops-ipv6 alpine nc -zv -w 5 2001:db8::10 22
   ```

   **TimeOps has its own domain** (Settings → Instance domain)? Run `install.sh` again now, with your `--version` and
   `--port`, so TimeOps also accepts its proxy on the new network.

3. Connect TimeOps. It keeps running:

   ```bash
   sudo docker network connect timeops-ipv6 timeops
   ```

4. In TimeOps, type the address without brackets (`2001:db8::10`) and click **Test connection**.

**Repeat step 3 after every [update](update.md)**: an update creates a new container.

When step 2 fails:

| Message | Check |
|---|---|
| `Network unreachable` | The machine TimeOps runs on has no IPv6 itself (`curl -6 https://ifconfig.me`), or its Docker is older than 27 (`docker version`) |
| `timed out` | A firewall blocks port 22 over IPv6: the server's (`sudo ufw status` must list `22/tcp (v6)`) or the provider's |

## "port 8080 is used by the container …"

The install script stops, before changing anything, when something else uses the port. Either install on another one:

```bash
sudo sh install.sh --version v0.1.0-dev.1 --port 9000    # your version
```

or, when you no longer need that container, remove its compose project and run the script again. If TimeOps deployed it
and still manages it, uninstall it there instead.

```bash
sudo docker compose ls -a                    # the project names
sudo docker compose -p <project> down        # keeps its volumes
```

**It is there although you removed Docker?** The `docker-uninstall` profile keeps images, containers and volumes unless
`delete_data` is true. When Docker is installed again, old containers can start again.

## "Ports 80 / 443 are taken" (`DOCKER_PROXY_PORTS_TAKEN`)

**Install proxy** needs both ports, and the message names what uses them. TimeOps never takes over a proxy it did not
create.

**It names `timeops-proxy-traefik-1`:** that is the proxy of an earlier TimeOps installation, which the new one does not
know. Remove it only when no other TimeOps manages this server: **its domains stop working** until you install the new
proxy and add them again.

1. Remove the old proxy:

   ```bash
   sudo docker compose -p timeops-proxy down
   ```

2. Move its routes and certificates aside, signed in as the SSH user TimeOps uses for this server:

   ```bash
   mv ~/.timeops/docker/timeops-proxy ~/.timeops/docker/timeops-proxy.old
   ```

3. Click **Install proxy** again.

**It names something else** (another web server or proxy): stop it, or use another server for your domains.
