#!/usr/bin/env bash
set -euo pipefail
umask 077
root=/opt/housechat
release=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
[[ "$release" =~ ^/opt/housechat/releases/[a-f0-9]{40}$ ]]
export WEB_IMAGE="${1:?Supply immutable web image digest}"
export INGEST_IMAGE="${2:?Supply immutable ingest image digest}"
registry_user="${3:?Supply GHCR user}"
[[ "$WEB_IMAGE" =~ ^ghcr\.io/[a-z0-9._-]+/housechat-web@sha256:[a-f0-9]{64}$ ]]
[[ "$INGEST_IMAGE" =~ ^ghcr\.io/[a-z0-9._-]+/housechat-ingest@sha256:[a-f0-9]{64}$ ]]
[[ -f "$root/.env" && ! -L "$root/.env" && "$(stat -c %a "$root/.env")" == 600 ]]

exec 9>"$root/.deployment.lock"
flock -n 9 || { echo 'Another HouseChat deployment is running' >&2; exit 1; }
export COMPOSE_PROJECT_NAME=housechat COMPOSE_FILE="$release/compose.yaml" COMPOSE_ENV_FILES="$root/.env"
export DOCKER_CONFIG
DOCKER_CONFIG=$(mktemp -d "$root/.docker-login.XXXXXX")
previous=$(readlink -f "$root/current" || true)
cutover=false
migration_marker="$root/.migration-in-progress"

cleanup() {
  local result=$?
  if (( result != 0 )) && [[ "$cutover" == true ]]; then
    docker compose logs --tail 50 web ingest || true
    if [[ -e "$migration_marker" ]]; then
      docker compose stop web ingest || true
      echo 'Migration or post-migration rollout failed. Review the backups before restoring an older release.' >&2
    elif [[ -f "$previous/images" ]]; then
      local -a images
      mapfile -t images < "$previous/images"
      COMPOSE_FILE="$previous/compose.yaml" WEB_IMAGE="${images[0]}" INGEST_IMAGE="${images[1]}" \
        docker compose up -d --no-deps --pull never web ingest || echo 'Previous release could not be restarted.' >&2
    fi
  fi
  rm -f -- "$DOCKER_CONFIG/config.json"
  rmdir -- "$DOCKER_CONFIG" 2>/dev/null || true
  exit "$result"
}
trap cleanup EXIT

docker login ghcr.io --username "$registry_user" --password-stdin
docker compose config --quiet
docker compose pull web ingest
docker compose up -d --wait --wait-timeout 120 postgres

if docker compose run -T --rm --no-deps --pull never web --check-migrations; then
  echo 'No pending database migrations.'
else
  result=$?
  if (( result != 10 )); then exit "$result"; fi
  cutover=true
  docker compose stop web ingest
  bash "$release/backup.sh" "$root/backups"
  touch "$migration_marker"
  docker compose run -T --rm --no-deps --pull never web --migrate
fi

cutover=true
docker compose up -d --no-deps --pull never web ingest
binding=$(docker compose port web 8080)
[[ "$binding" =~ ^127\.0\.0\.1:[0-9]{1,5}$ ]]
ready=false
for (( attempt = 0; attempt < 60; attempt++ )); do
  if curl -fsS --max-time 2 "http://$binding/healthz" > /dev/null 2>&1; then
    ready=true
    break
  fi
  sleep 2
done
[[ "$ready" == true ]] || { echo 'HouseChat did not become ready' >&2; exit 1; }

# Initial rollout can run while DNS and the certificate are being set up.
if [[ -r /etc/nginx/sites-enabled/housechat.in ]] &&
   grep -q 'ssl_certificate ' /etc/nginx/sites-enabled/housechat.in; then
  curl -fsS --max-time 15 --resolve housechat.in:443:127.0.0.1 https://housechat.in/healthz > /dev/null
fi
printf '%s\n%s\n' "$WEB_IMAGE" "$INGEST_IMAGE" > "$release/images"
ln -sfn -- "$release" "$root/current"
rm -f -- "$migration_marker"
cutover=false
echo "Deployed HouseChat; readiness passed. Release: $release"
