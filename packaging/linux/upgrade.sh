#!/usr/bin/env bash
# Replaces Api binaries and restarts the systemd unit. Does not touch
# /var/lib/maksit/postclient (mail, configuration.json, secrets, TLS).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
UNIT_NAME="maksit-postclient-sync.service"

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run as root (sudo ./upgrade.sh)." >&2
  exit 1
fi

systemctl stop "$UNIT_NAME" 2>/dev/null || true
exec "$ROOT/install.sh" "$@"
