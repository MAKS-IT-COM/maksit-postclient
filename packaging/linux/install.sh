#!/usr/bin/env bash
# Installs the Postclient Api host under /opt/maksit/postclient and enables the
# systemd unit. Shared mail data under /var/lib/maksit/postclient is created if
# missing and never wiped. Flatpak UI is separate.
#
# Usage:
#   sudo ./install.sh              # auto free port (prefer 7843)
#   sudo ./install.sh --port 8443  # require that port (fail if busy)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
INSTALL_ROOT="${POSTCLIENT_INSTALL_ROOT:-/opt/maksit/postclient}"
DATA_ROOT="${POSTCLIENT_DATA_ROOT:-/var/lib/maksit/postclient}"
SERVICE_USER="${POSTCLIENT_SERVICE_USER:-postclient}"
UNIT_NAME="maksit-postclient-sync.service"
API_BIN="MaksIT.PostClient"
PREFERRED_PORT=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --port)
      if [[ $# -lt 2 ]]; then
        echo "--port requires a number." >&2
        exit 1
      fi
      PREFERRED_PORT="$2"
      shift 2
      ;;
    *)
      echo "Unknown argument: $1" >&2
      echo "Usage: sudo ./install.sh [--port N]" >&2
      exit 1
      ;;
  esac
done

if [[ "$(id -u)" -ne 0 ]]; then
  echo "Run as root (sudo ./install.sh)." >&2
  exit 1
fi

if [[ ! -x "$ROOT/$API_BIN" && ! -f "$ROOT/$API_BIN" ]]; then
  echo "Missing $API_BIN next to install.sh (extract the host tarball first)." >&2
  exit 1
fi

id "$SERVICE_USER" >/dev/null 2>&1 || useradd --system --home-dir "$DATA_ROOT" --shell /usr/sbin/nologin "$SERVICE_USER"
install -d -o "$SERVICE_USER" -g "$SERVICE_USER" "$DATA_ROOT"
install -d "$INSTALL_ROOT"

# Preserve data; replace binaries only.
rsync -a --delete \
  --exclude 'install.sh' \
  --exclude 'upgrade.sh' \
  --exclude 'uninstall.sh' \
  --exclude "$UNIT_NAME" \
  "$ROOT"/ "$INSTALL_ROOT"/
chmod +x "$INSTALL_ROOT/$API_BIN" || true

UNIT_SRC="$ROOT/$UNIT_NAME"
if [[ -f "$UNIT_SRC" ]]; then
  sed "s|/opt/maksit/postclient|$INSTALL_ROOT|g; s|/var/lib/maksit/postclient|$DATA_ROOT|g; s|User=postclient|User=$SERVICE_USER|g; s|Group=postclient|Group=$SERVICE_USER|g" \
    "$UNIT_SRC" > "/etc/systemd/system/$UNIT_NAME"
else
  cat > "/etc/systemd/system/$UNIT_NAME" <<EOF
[Unit]
Description=MaksIT Postclient Api
After=network-online.target

[Service]
Type=notify
User=$SERVICE_USER
Group=$SERVICE_USER
ExecStart=$INSTALL_ROOT/$API_BIN
Environment=POSTCLIENT_SHARED_DIR=$DATA_ROOT
Restart=on-failure
RestartSec=15
NoNewPrivileges=true
ProtectHome=read-only
ReadWritePaths=$DATA_ROOT

[Install]
WantedBy=multi-user.target
EOF
fi

# Stop before re-provision so the preferred port is not held by ourselves.
systemctl stop "$UNIT_NAME" 2>/dev/null || true

PROVISION_ARGS=(--provision-connection)
if [[ -n "$PREFERRED_PORT" ]]; then
  PROVISION_ARGS+=(--port "$PREFERRED_PORT")
fi

echo "Provisioning Api connection (free port + Api key)..."
if ! sudo -u "$SERVICE_USER" env POSTCLIENT_SHARED_DIR="$DATA_ROOT" \
  "$INSTALL_ROOT/$API_BIN" "${PROVISION_ARGS[@]}"; then
  echo "Provision failed. If you passed --port, choose a free port or omit --port for auto." >&2
  exit 1
fi

# pairing.txt is for the Flatpak/desktop operator; keep it group-readable.
if [[ -f "$DATA_ROOT/pairing.txt" ]]; then
  chown "$SERVICE_USER:$SERVICE_USER" "$DATA_ROOT/pairing.txt" || true
  chmod 640 "$DATA_ROOT/pairing.txt" || true
fi

systemctl daemon-reload
systemctl enable --now "$UNIT_NAME"
echo "Installed Api service $UNIT_NAME."
echo "Data directory (preserved across upgrades/uninstall): $DATA_ROOT"
echo "Pairing file (port, BaseUrl, Api key for the client): $DATA_ROOT/pairing.txt"
echo "Flatpak / desktop UI: Settings → Connection — Detect (same PC) or paste pairing.txt."
if [[ -f "$DATA_ROOT/pairing.txt" ]]; then
  echo "---- pairing.txt ----"
  cat "$DATA_ROOT/pairing.txt"
  echo "--------------------"
fi
