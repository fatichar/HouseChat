#!/usr/bin/env bash
set -euo pipefail
[[ "$GITHUB_SHA" =~ ^[a-f0-9]{40}$ ]]
[[ "$WEB_IMAGE" =~ ^ghcr\.io/[a-z0-9._-]+/housechat-web@sha256:[a-f0-9]{64}$ ]]
[[ "$INGEST_IMAGE" =~ ^ghcr\.io/[a-z0-9._-]+/housechat-ingest@sha256:[a-f0-9]{64}$ ]]
[[ "$GHCR_USER" =~ ^[a-zA-Z0-9][a-zA-Z0-9_-]*(\[bot\])?$ ]]

ssh_options=(-i "$RUNNER_TEMP/housechat-key" -o BatchMode=yes -o StrictHostKeyChecking=yes
  -o "UserKnownHostsFile=$RUNNER_TEMP/housechat-known-hosts" -o ConnectTimeout=30
  -o ServerAliveInterval=15 -o ServerAliveCountMax=4)
destination="$VPS_USER@$VPS_HOST"
printf '%s' "$GHCR_TOKEN" | ssh "${ssh_options[@]}" -p "$VPS_PORT" "$destination" \
  "deploy $GITHUB_SHA $WEB_IMAGE $INGEST_IMAGE $GHCR_USER"
