#!/bin/sh
# Removes TimeOps installed by deploy/docker/install.sh (docs/releases.md "Install on a server"):
#   sudo sh uninstall.sh            # removes the container; keeps the data volume, the master key and the image
#   sudo sh uninstall.sh --purge    # also deletes the data volume, the master key, the compose file and the image (asks first)
#   sudo sh uninstall.sh --purge --yes    # without asking (scripts)
# Default: install.sh later starts TimeOps again on the same data. --purge first copies the database to
# /root/timeops-final-<time>.db (when the container runs); without the master key that copy cannot be read, so save
# the key first (cat /etc/timeops/master.env). Docker itself and the apps TimeOps deployed are never touched.
set -eu

image=${TIMEOPS_IMAGE:-ghcr.io/time-forge/timeops}
name=${TIMEOPS_PROJECT:-${TIMEOPS_CONTAINER:-timeops}}  # TIMEOPS_CONTAINER: the name before the compose file
volume=${TIMEOPS_VOLUME:-timeops-data}
app_dir=${TIMEOPS_DIR:-/opt/timeops}
compose_file=$app_dir/compose.yaml
key_dir=${TIMEOPS_CONFIG_DIR:-/etc/timeops}
key_file=$key_dir/master.env
backup_dir=${TIMEOPS_BACKUP_DIR:-/root}
purge=false
yes=false

while [ $# -gt 0 ]; do
  case "$1" in
    --purge) purge=true; shift ;;
    -y|--yes) yes=true; shift ;;
    -h|--help) sed -n '2,8p' "$0" 2>/dev/null || true; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

step() { printf '\n==> %s\n' "$*"; }
fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

[ "$(id -u)" -eq 0 ] || fail "run it as root: sudo sh $0"
command -v docker >/dev/null 2>&1 || fail "docker not found: nothing to remove"
docker info >/dev/null 2>&1 || fail "Docker is not running (systemctl start docker), it is needed to remove the container"

has_container=false; docker container inspect "$name" >/dev/null 2>&1 && has_container=true
has_volume=false; docker volume inspect "$volume" >/dev/null 2>&1 && has_volume=true
if [ "$has_container" = false ] && [ "$has_volume" = false ] && [ ! -e "$key_file" ]; then
  echo "TimeOps is not installed here (no container $name, no volume $volume, no $key_file)."
  exit 0
fi

if [ "$purge" = true ]; then
  cat <<EOF
This deletes TimeOps for good:
  - the container $name
  - the volume $volume (database: users, servers, clusters, credentials, secrets, runs, audit log; backups in it)
  - the master key $key_file
  - the compose file $compose_file
  - the images $image:*
Docker, and the apps TimeOps deployed on your servers and clusters, stay as they are.
EOF
  if [ "$yes" != true ]; then
    printf 'Type "delete" to continue: '
    answer=$( (read -r a < /dev/tty && printf '%s' "$a") 2>/dev/null ) || fail "no terminal to confirm: add --yes"
    [ "$answer" = delete ] || fail "cancelled, nothing changed"
  fi
fi

# --- last copy of the database (purge only) ------------------------------------------------------------------------
if [ "$purge" = true ] && [ "$has_container" = true ] \
  && [ "$(docker inspect -f '{{.State.Running}}' "$name")" = true ] \
  && docker exec "$name" test -f /data/timeops.db; then
  file=timeops-final-$(date -u +%Y%m%dT%H%M%SZ).db
  step "Copying the database to $backup_dir/$file"
  docker exec "$name" sqlite3 /data/timeops.db "VACUUM INTO '/tmp/$file'"
  mkdir -p "$backup_dir"
  docker cp "$name:/tmp/$file" "$backup_dir/$file"
  docker exec "$name" rm -f "/tmp/$file"
  chmod 600 "$backup_dir/$file"
  saved=$backup_dir/$file
fi

# --- container -----------------------------------------------------------------------------------------------------
if [ "$has_container" = true ]; then
  step "Removing the container $name"
  if [ -f "$compose_file" ]; then
    # Its network stays when the proxy is still joined to it (Settings → Instance domain); harmless, removed with the proxy.
    docker compose -p "$name" -f "$compose_file" down --remove-orphans || echo "compose could not remove everything; removing the container"
  fi
  # An install from before the compose file (plain docker run), or what compose left.
  if docker container inspect "$name" >/dev/null 2>&1; then docker rm -f "$name" >/dev/null; fi
else
  echo "No container $name."
fi

if [ "$purge" != true ]; then
  cat <<EOF

TimeOps is stopped and its container removed. Kept:
  Data:        Docker volume $volume$( [ "$has_volume" = true ] || printf ' (not found)')
  Master key:  $key_file$( [ -s "$key_file" ] || printf ' (not found)')
Start it again on the same data: sudo sh install.sh --version vX.Y.Z
Delete everything: sudo sh $0 --purge
EOF
  exit 0
fi

# --- purge ---------------------------------------------------------------------------------------------------------
if [ "$has_volume" = true ]; then
  step "Deleting the volume $volume"
  docker volume rm "$volume" >/dev/null
fi
if [ -e "$key_file" ]; then
  step "Deleting the master key $key_file"
  rm -f "$key_file"
  rmdir "$key_dir" 2>/dev/null || true
fi
if [ -e "$compose_file" ]; then
  step "Deleting the compose file $compose_file"
  rm -f "$compose_file"
  rmdir "$app_dir" 2>/dev/null || true
fi
images=$(docker images "$image" --format '{{.Repository}}:{{.Tag}}')
if [ -n "$images" ]; then
  step "Deleting the images"
  # shellcheck disable=SC2086 # one image per word
  docker rmi $images >/dev/null || echo "some images are still in use; left in place"
fi

echo
echo "TimeOps is removed."
if [ -n "${saved:-}" ]; then
  echo "  Last database copy: $saved (readable only with the master key you saved; delete it when no longer needed)"
fi
