#!/usr/bin/env sh
# Nightly Postgres backup. Run from cron on the VPS, e.g.:
# See README.md for the production Compose settings.
set -eu
umask 077
directory=${1:-deploy/backups}
mkdir -p "$directory"
stamp=$(date -u +%Y%m%dT%H%M%SZ)
temporary=$(mktemp "$directory/.housechat-XXXXXX")
trap 'rm -f -- "$temporary"' EXIT
trap 'exit 1' HUP INT TERM
docker compose exec -T postgres pg_dump -U housechat -d housechat --format=custom > "$temporary"
mv -- "$temporary" "$directory/housechat-$stamp.dump"
find "$directory" -maxdepth 1 -type f -name 'housechat-*.dump' -mtime +14 -delete
echo "Backup saved: $directory/housechat-$stamp.dump"
