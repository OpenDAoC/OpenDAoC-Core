#!/bin/sh
set -eu

export HOST="0.0.0.0"
export NITRO_HOST="0.0.0.0"
export NITRO_PORT="${PORT:-3000}"
export DISCORD_GATEWAY_WEBHOOK_URL="${DISCORD_GATEWAY_WEBHOOK_URL:-http://127.0.0.1:${NITRO_PORT}/eve/v1/discord_mentions}"

data_root="${BLACKTHORN_DATA_ROOT:-/data}"
mkdir -p "$data_root/.eve" "$data_root/repositories"
if [ ! -e .eve ]; then
  ln -s "$data_root/.eve" .eve
fi

export BLACKTHORN_REPOSITORY_ROOT="${BLACKTHORN_REPOSITORY_ROOT:-$data_root/repositories}"
export BLACKTHORN_REPOSITORIES_FILE="${BLACKTHORN_REPOSITORIES_FILE:-$data_root/repositories.json}"

npm run repositories:sync
npm run index
npm run repositories:watch &

exec npm start
