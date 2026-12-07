#!/bin/sh
# Installs or upgrades TimeOps on a Linux server with Docker (docs/releases.md "Install on a server"):
#   curl -fsSL https://raw.githubusercontent.com/time-forge/TimeOps/main/deploy/docker/install.sh -o install.sh
#   sudo sh install.sh                      # the newest release
#   sudo sh install.sh --version v0.2.0     # a fixed release (pre-releases too)
#   sudo sh install.sh --port 9000          # another host port (default 8080)
# Installs Docker when missing, keeps the master key in /etc/timeops/master.env (created once, never replaced, never
# printed), runs the container `timeops` on 0.0.0.0:<port> with the volume `timeops-data`. Run it again to upgrade:
# the database is backed up into the volume (/data/backups) before the container is replaced.
set -eu

repo=https://github.com/time-forge/TimeOps
image=${TIMEOPS_IMAGE:-ghcr.io/time-forge/timeops}
name=${TIMEOPS_CONTAINER:-timeops}
volume=${TIMEOPS_VOLUME:-timeops-data}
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
    -h|--help) sed -n '2,9p' "$0" 2>/dev/null || true; exit 0 ;;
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

if docker container inspect "$name" >/dev/null 2>&1; then
  if [ "$(docker inspect -f '{{.State.Running}}' "$name")" = true ] \
    && docker exec "$name" test -f /data/timeops.db; then
    backup=/data/backups/timeops-$(date -u +%Y%m%dT%H%M%SZ).db
    step "Backing up the database to $backup (in the volume $volume)"
    docker exec "$name" mkdir -p /data/backups
    docker exec "$name" sqlite3 /data/timeops.db "VACUUM INTO '$backup'"
  fi
  step "Replacing the container $name"
  docker rm -f "$name" >/dev/null
fi

step "Starting TimeOps $tag on port $port"
docker run -d --name "$name" --restart unless-stopped \
  -p "0.0.0.0:$port:8080" \
  -v "$volume:/data" \
  --env-file "$key_file" \
  --log-opt max-size=10m --log-opt max-file=5 \
  "$image:$tag" >/dev/null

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
  Upgrade:     sudo sh $0 --version vX.Y.Z
EOF
if [ "$new_key" = true ]; then
  cat <<EOF

  ! Save the master key now, apart from this server (password manager): cat $key_file
    Without it no backup can be read.
  ! Create the first admin right away: until one exists, whoever opens the page becomes the system admin.
    The page is plain HTTP; put TimeOps behind a domain with HTTPS before using it for real.
EOF
fi
