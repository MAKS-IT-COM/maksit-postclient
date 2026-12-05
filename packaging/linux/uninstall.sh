#!/usr/bin/env bash
# Removes the Api systemd unit and /opt/maksit/postclient binaries.
# Keeps /var/lib/maksit/postclient (shared mail store) intact.
set -euo pipefail

INSTALL_ROOT="${POSTCLIENT_INSTALL_ROOT:-/opt/maksit/postclient}"
DATA_ROOT="${POSTCLIENT_DATA_ROOT:-/var/lib/maksit/postclient}"
UNIT_NAME="maksit-postclient-sync.service"

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run as root (sudo ./uninstall.sh)." >&2
  exit 1
fi

systemctl disable --now "$UNIT_NAME" 2>/dev/null || true
rm -f "/etc/systemd/system/$UNIT_NAME"
systemctl daemon-reload
rm -rf "$INSTALL_ROOT"
echo "Removed Api service and $INSTALL_ROOT."
echo "Shared data kept at $DATA_ROOT (delete manually only if you intend to wipe mail)."
