#!/bin/sh
# Installs or upgrades TimeOps on a Linux server with Docker (docs/releases.md "Install on a server"):
#   curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
#   sudo sh install.sh                      # the newest release
#   sudo sh install.sh --version v0.2.0     # a fixed release (pre-releases too)
#   sudo sh install.sh --port 9000          # another host port (default 8080)
# Installs Docker when missing, keeps the master key in /etc/timeops/master.env (created once, never replaced, never
# printed), writes /opt/timeops/compose.yaml and runs it as the compose project `timeops` (container `timeops` on
# 0.0.0.0:<port>, volume `timeops-data`). Run it again to upgrade: the database is backed up into the volume
# (/data/backups) before the container is replaced. The project and service names are fixed: Settings → Instance
# domain finds TimeOps by them (InstanceDomain in the backend).
set -eu

repo=https://github.com/time-forge/TimeOps
image=${TIMEOPS_IMAGE:-ghcr.io/time-forge/timeops}
# Project, service and container share the name; change it only for tests (Instance domain looks for "timeops").
name=${TIMEOPS_PROJECT:-${TIMEOPS_CONTAINER:-timeops}}  # TIMEOPS_CONTAINER: the name before the compose file
volume=${TIMEOPS_VOLUME:-timeops-data}
app_dir=${TIMEOPS_DIR:-/opt/timeops}
compose_file=$app_dir/compose.yaml
key_dir=${TIMEOPS_CONFIG_DIR:-/etc/timeops}
key_file=$key_dir/master.env
version=${TIMEOPS_VERSION:-}
port=${TIMEOPS_PORT:-8080}

while [ $# -gt 0 ]; do
  case "$1" in
    --version) version=${2:-}; [ -n "$version" ] || { echo "--version needs a value (vX.Y.Z)" >&2; exit 2; }; shift 2 ;;
    --version=*) version=${1#--version=}; shift ;;
    --port) port=${2:-}; shift 2 ;;
    --port=*) port=${1#--port=}; shift ;;
    -h|--help) sed -n '2,11p' "$0" 2>/dev/null || true; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

step() { printf '\n==> %s\n' "$*"; }
fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

# --- checks --------------------------------------------------------------------------------------------------------
[ "$(uname -s)" = Linux ] || fail "this installer is for Linux servers (desktop: see docs/user-guide/desktop)"
[ "$(id -u)" -eq 0 ] || fail "run it as root: sudo sh $0"
case "$(uname -m)" in x86_64|amd64|aarch64|arm64) ;; *) fail "unsupported architecture $(uname -m) (amd64, arm64)" ;; esac
case "$port" in ''|*[!0-9]*) fail "--port must be a number" ;; esac
command -v curl >/dev/null 2>&1 || fail "curl is required (apt install curl / dnf install curl)"
if command -v snap >/dev/null 2>&1 && snap list docker >/dev/null 2>&1; then
  fail "Docker from snap is not supported: snap remove docker, then run this again"
fi

# --- version -------------------------------------------------------------------------------------------------------
if [ -z "$version" ]; then
  # releases/latest redirects to .../tag/vX.Y.Z (pre-releases are never "latest").
  version=$(curl -fsSI "$repo/releases/latest" | tr -d '\r' | sed -n 's#^[Ll]ocation: .*/tag/##p' | tail -n 1)
  [ -n "$version" ] || fail "no stable release found; pass one: --version vX.Y.Z ($repo/releases)"
fi
tag=${version#v}
case "$tag" in [0-9]*.[0-9]*.[0-9]*) ;; *) fail "version '$version' is not vX.Y.Z" ;; esac

# --- Docker --------------------------------------------------------------------------------------------------------
if ! command -v docker >/dev/null 2>&1; then
  step "Installing Docker"
  tmp=$(mktemp)
  curl -fsSL https://get.docker.com -o "$tmp"
  sh "$tmp"
  rm -f "$tmp"
fi
if command -v systemctl >/dev/null 2>&1; then systemctl enable --now docker >/dev/null 2>&1 || true; fi
docker info >/dev/null 2>&1 || fail "Docker is installed but not running (systemctl status docker)"
docker compose version >/dev/null 2>&1 || fail "the Docker Compose plugin is missing (apt install docker-compose-plugin)"

# --- port: checked before anything changes, so a conflict never leaves TimeOps stopped -----------------------------
if ! docker port "$name" 2>/dev/null | grep -q ":$port\$"; then
  owner=$(docker ps --filter "publish=$port" --format '{{.Names}}' | head -n 1)
  [ -z "$owner" ] || fail "port $port is used by the container $owner. Pick another port: sudo sh $0 --port 9000"
  if command -v ss >/dev/null 2>&1 && ss -ltnH "sport = :$port" | grep -q .; then
    fail "port $port is already used on this server (sudo ss -ltnp 'sport = :$port'). Pick another port: --port 9000"
  fi
fi

# --- master key ----------------------------------------------------------------------------------------------------
if [ ! -s "$key_file" ]; then
  if docker volume inspect "$volume" >/dev/null 2>&1; then
    # A new key cannot read an existing database: TimeOps would refuse to start.
    fail "the volume $volume exists but $key_file is missing. Put the saved key back first:
  mkdir -p $key_dir && printf 'Encryption__MasterKey=%s\n' '<your key>' > $key_file && chmod 600 $key_file"
  fi
  step "Creating the master key"
  umask 077
  mkdir -p "$key_dir"
  printf 'Encryption__MasterKey=%s\n' "$(openssl rand -base64 32 2>/dev/null || head -c 32 /dev/urandom | base64)" > "$key_file"
  chmod 600 "$key_file"
  new_key=true
else
  new_key=false
fi

# --- pull, back up, replace ----------------------------------------------------------------------------------------
step "Pulling $image:$tag"
if ! docker pull "$image:$tag"; then
  # A tag never changes, so a copy already on the server (docker load, an earlier pull) is the same image.
  docker image inspect "$image:$tag" >/dev/null 2>&1 || fail "could not pull $image:$tag (does the version exist? $repo/releases)"
  echo "Using the copy of $image:$tag already on this server."
fi

# The proxy (Settings → Instance domain) joins TimeOps' own compose network, so that network's subnet is the only place
# X-Forwarded-* is accepted from (docs/releases.md "Behind a proxy"). timeops-ipv6: the optional network of
# docs/user-guide/server/troubleshooting.md. Prints the subnets separated by commas, nothing when there is none.
proxy_networks() {
  for network in "${name}_default" timeops-ipv6; do
    subnets=$(docker network inspect -f '{{range .IPAM.Config}}{{println .Subnet}}{{end}}' "$network" 2>/dev/null) || continue
    printf '%s\n' "$subnets"
  done | grep -E '^[0-9a-fA-F.:]+/[0-9]+$' | paste -sd, -
}

# The compose file: every value is a checked number or subnet, a fixed name or a path of this script, never user text.
write_compose() {
  trusted_proxies=$(proxy_networks)
  mkdir -p "$app_dir"
  chmod 700 "$app_dir"
  tmp=$(mktemp "$app_dir/.compose.XXXXXX")
  cat > "$tmp" <<EOF
# Written by install.sh; run it again instead of editing (changes here are replaced on the next upgrade).
name: $name
services:
  $name:
    image: $image:$tag
    container_name: $name
    restart: unless-stopped
    ports:
      - "0.0.0.0:$port:8080"
    env_file:
      - $key_file
    environment:
      # Only the proxy on these networks may say who the client is and that the page is HTTPS (Secure cookie).
      Network__TrustedProxies: "$trusted_proxies"
    volumes:
      - $volume:/data
    logging:
      driver: json-file
      options:
        max-size: 10m
        max-file: "5"
volumes:
  $volume:
    external: true
EOF
  chmod 600 "$tmp"
  mv "$tmp" "$compose_file"
}

if docker container inspect "$name" >/dev/null 2>&1; then
  if [ "$(docker inspect -f '{{.State.Running}}' "$name")" = true ] \
    && docker exec "$name" test -f /data/timeops.db; then
    backup=/data/backups/timeops-$(date -u +%Y%m%dT%H%M%SZ).db
    step "Backing up the database to $backup (in the volume $volume)"
    docker exec "$name" mkdir -p /data/backups
    docker exec "$name" sqlite3 /data/timeops.db "VACUUM INTO '$backup'"
  fi
  if [ "$(docker inspect -f '{{index .Config.Labels "com.docker.compose.project"}}' "$name")" != "$name" ]; then
    # An install from before the compose file (plain docker run): compose would refuse the taken container name.
    step "Replacing the container $name"
    docker rm -f "$name" >/dev/null
  fi
fi

docker volume create "$volume" >/dev/null
# The shared network template databases join (DockerNetworks in TimeOps.Docker; a test keeps the names in step):
# created only when missing, never removed (uninstall.sh leaves it too). TimeOps ensures it on every host as well.
docker network inspect timeops-network >/dev/null 2>&1 || \
  docker network create --driver bridge --label io.timeops.owner=timeops timeops-network >/dev/null
write_compose
if ! docker network inspect "${name}_default" >/dev/null 2>&1; then
  # First install: let compose create its network (nothing starts), then write the file again with the subnet it got.
  docker compose -p "$name" -f "$compose_file" up --no-start
  write_compose
fi
step "Starting TimeOps $tag on port $port"
docker compose -p "$name" -f "$compose_file" up -d --remove-orphans

printf 'Waiting for TimeOps to be ready'
ready=false
i=0
while [ $i -lt 60 ]; do
  if curl -fsS -o /dev/null "http://127.0.0.1:$port/readyz" 2>/dev/null; then ready=true; break; fi
  [ "$(docker inspect -f '{{.State.Running}}' "$name" 2>/dev/null)" = true ] || break
  printf '.'; sleep 2; i=$((i + 1))
done
echo
if [ "$ready" != true ]; then
  docker logs --tail 30 "$name" >&2 || true
  fail "TimeOps did not become ready (docker logs $name)"
fi

# --- done ----------------------------------------------------------------------------------------------------------
ip=$(ip route get 1 2>/dev/null | sed -n 's/.* src \([0-9.]*\).*/\1/p')
cat <<EOF

TimeOps $tag is running.

  Open:        http://${ip:-<server-ip>}:$port   (or the server's public IP; open port $port in the cloud firewall)
  Master key:  $key_file
  Data:        Docker volume $volume
  Compose:     $compose_file (project $name)
  Upgrade:     sudo sh $0 --version vX.Y.Z
EOF
if [ "$new_key" = true ]; then
  cat <<EOF

  ! Save the master key now, apart from this server (password manager): cat $key_file
    Without it no backup can be read.
  ! The page is plain HTTP; put TimeOps behind a domain with HTTPS before using it for real.
EOF
fi
