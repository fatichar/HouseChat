#!/usr/bin/env sh
# Nightly Postgres backup. Run from cron on the VPS, e.g.:
#   15 2 * * *  cd /opt/housechat && ./deploy/backup.sh >> /var/log/housechat-backup.log 2>&1
# Then copy deploy/backups/ off the server (rclone to R2/B2) and prune old files.
set -eu
mkdir -p deploy/backups
stamp=$(date -u +%Y%m%dT%H%M%SZ)
docker compose exec -T postgres pg_dump -U housechat -d housechat --format=custom > "deploy/backups/housechat-$stamp.dump"
find deploy/backups -name 'housechat-*.dump' -mtime +14 -delete
echo "backup ok: housechat-$stamp.dump"
