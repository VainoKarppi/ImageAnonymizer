#!/usr/bin/env bash
#
# Installs ImageAnonymizer as a systemd service.
#
# Run from an extracted Linux release folder:
#   sudo bash deploy/install-service.sh
#
# The service runs as the "imageanonymizer" user from /opt/imageanonymizer.
# Existing settings.json and downloaded model files are kept; other release files are replaced.

set -euo pipefail

SERVICE_NAME=imageanonymizer
SERVICE_USER=imageanonymizer
INSTALL_DIR=/opt/imageanonymizer
UNIT_FILE="/etc/systemd/system/${SERVICE_NAME}.service"

fail() {
    echo "$1" >&2
    exit 1
}

# The script lives in deploy/, so the release folder is one level up.
cd -- "$(dirname -- "$0")/.."

if [[ $EUID -ne 0 ]]; then
    fail 'Run with sudo.'
fi

if [[ ! -f ImageAnonymizer ]]; then
    fail 'Run from an extracted Linux release.'
fi

if ! getent passwd "$SERVICE_USER" >/dev/null; then
    useradd --system --user-group --home-dir "$INSTALL_DIR" --shell /usr/sbin/nologin "$SERVICE_USER"
fi

systemctl stop "${SERVICE_NAME}.service" 2>/dev/null || true
install -d -m 0755 "$INSTALL_DIR"

# Keep existing settings and models; copy release files only.
for item in *; do
    case "$item" in
        settings.json|settings-local.json|models) continue ;;
    esac
    cp -a -- "$item" "$INSTALL_DIR/"
done

chmod +x "$INSTALL_DIR/ImageAnonymizer"
chown -R "${SERVICE_USER}:${SERVICE_USER}" "$INSTALL_DIR"

cat > "$UNIT_FILE" <<'UNIT'
[Unit]
Description=ImageAnonymizer
After=network-online.target
Wants=network-online.target

[Service]
User=imageanonymizer
Group=imageanonymizer
WorkingDirectory=/opt/imageanonymizer
ExecStart=/opt/imageanonymizer/ImageAnonymizer --server --log-file
Restart=on-failure
RestartSec=10
Environment=DOTNET_EnableDiagnostics=0

CapabilityBoundingSet=
AmbientCapabilities=
NoNewPrivileges=true
PrivateTmp=true
PrivateDevices=true
ProtectSystem=strict
ProtectHome=true
ProtectClock=true
ProtectHostname=true
ProtectKernelLogs=true
ProtectKernelModules=true
ProtectKernelTunables=true
ProtectControlGroups=true
ProtectProc=invisible
RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX
RestrictNamespaces=true
RestrictRealtime=true
RestrictSUIDSGID=true
RemoveIPC=true
LockPersonality=true
UMask=0077
ReadWritePaths=/opt/imageanonymizer

[Install]
WantedBy=multi-user.target
UNIT

systemctl daemon-reload
systemctl enable --now "${SERVICE_NAME}.service"
systemctl status "${SERVICE_NAME}.service" --no-pager || true
