#!/usr/bin/env bash
# Install as a root-owned forced command for the HouseChat GitHub Actions key.
set -euo pipefail
umask 077
root=/opt/housechat
repo=fatichar/HouseChat
command_text="${SSH_ORIGINAL_COMMAND:-}"

if [[ "$command_text" == probe ]]; then
  test -r "$root/.env"
  echo 'HouseChat deployment command ready'
  exit
fi

[[ "$command_text" != *$'\n'* ]]
read -r action revision web_image ingest_image registry_user extra <<< "$command_text"
[[ "$action" == deploy && -z "$extra" && "$revision" =~ ^[a-f0-9]{40}$ ]]
[[ "$web_image" =~ ^ghcr\.io/fatichar/housechat-web@sha256:[a-f0-9]{64}$ ]]
[[ "$ingest_image" =~ ^ghcr\.io/fatichar/housechat-ingest@sha256:[a-f0-9]{64}$ ]]
[[ "$registry_user" =~ ^[a-zA-Z0-9][a-zA-Z0-9_-]*(\[bot\])?$ ]]

# Only accept the current production branch and fetch its files directly from
# GitHub. The SSH key itself cannot upload Compose files or arbitrary scripts.
master=$(curl -fsS --max-time 15 -H 'Accept: application/vnd.github.sha' \
  "https://api.github.com/repos/$repo/commits/master")
if [[ "$master" != "$revision" ]]; then
  echo 'Skipping this rollout because its commit is no longer the tip of master.'
  exit 0
fi

release="$root/releases/$revision"
mkdir -p -- "$release"
for file in compose.yaml backup.sh rollout.sh; do
  temporary=$(mktemp "$release/.${file}.XXXXXX")
  if ! curl -fsS --max-time 15 "https://raw.githubusercontent.com/$repo/$revision/deploy/$file" -o "$temporary"; then
    rm -f -- "$temporary"
    exit 1
  fi
  mv -f -- "$temporary" "$release/$file"
done
exec bash "$release/rollout.sh" "$web_image" "$ingest_image" "$registry_user"
