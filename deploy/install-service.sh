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

if [[ "$(pwd -P)" == "$INSTALL_DIR" ]]; then
    fail 'Extract the release to a separate staging directory first.'
fi

# Check compatibility before stopping a live service. No network lookups.
checksums="$PWD/models.sha256"
if [[ -d models ]]; then
    sha256sum --check "$checksums"
else
    [[ -f "$INSTALL_DIR/settings.json" ]] || fail 'Use the full archive for first installation.'
    (cd "$INSTALL_DIR" && sha256sum --check "$checksums") || fail 'Installed models do not match. Use the full archive.'
fi

if ! getent passwd "$SERVICE_USER" >/dev/null; then
    useradd --system --user-group --home-dir "$INSTALL_DIR" --shell /usr/sbin/nologin "$SERVICE_USER"
fi

if systemctl is-active --quiet "${SERVICE_NAME}.service"; then
    systemctl stop "${SERVICE_NAME}.service"
fi
install -d -m 0755 "$INSTALL_DIR"

# Preserve local configuration. Only full archives provide initial settings and weights.
for item in ImageAnonymizer models.json models.sha256 web docs licenses deploy release.json sbom.cdx.json models; do
    if [[ -e "$item" ]]; then
        cp -a -- "$item" "$INSTALL_DIR/"
    fi
done
for config in settings.json settings-local.json; do
    if [[ -f "$config" && ! -e "$INSTALL_DIR/$config" ]]; then
        install -m 0640 -o root -g "$SERVICE_USER" "$config" "$INSTALL_DIR/$config"
    fi
done

chmod +x "$INSTALL_DIR/ImageAnonymizer"
(cd "$INSTALL_DIR" && sha256sum --check models.sha256)
chown -R root:"$SERVICE_USER" "$INSTALL_DIR"
chmod -R u+rwX,g+rX,go-w,o-rwx "$INSTALL_DIR"

cat > "$UNIT_FILE" <<'UNIT'
[Unit]
Description=ImageAnonymizer
After=network-online.target
Wants=network-online.target

[Service]
User=imageanonymizer
Group=imageanonymizer
WorkingDirectory=/opt/imageanonymizer
ExecStart=/opt/imageanonymizer/ImageAnonymizer --server --log-file /var/log/imageanonymizer/ImageAnonymizer.log
LogsDirectory=imageanonymizer
StateDirectory=imageanonymizer
Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/lib/imageanonymizer/bundle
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

[Install]
WantedBy=multi-user.target
UNIT

systemctl daemon-reload
systemctl enable --now "${SERVICE_NAME}.service"
systemctl status "${SERVICE_NAME}.service" --no-pager || true
