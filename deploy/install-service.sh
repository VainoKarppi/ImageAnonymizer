#!/usr/bin/env bash
set -euo pipefail
# Run from a Linux release folder; installs a dedicated system service.
[[ $EUID == 0 ]] || { echo 'Run with sudo'; exit 1; }
cd -- "$(dirname -- "$0")/.."
command -v dotnet >/dev/null && dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.' || { echo 'Install ASP.NET Core Runtime 10 first.'; exit 1; }
[[ -f ImageAnonymizer && -f ImageAnonymizer.dll ]] || { echo 'Run from an extracted Linux release.'; exit 1; }
getent passwd imageanonymizer >/dev/null || useradd --system --user-group --home-dir /opt/imageanonymizer --shell /usr/sbin/nologin imageanonymizer
systemctl stop imageanonymizer.service 2>/dev/null || true
install -d -m 0755 /opt/imageanonymizer
# Keep existing settings and models; copy release files only.
for item in *; do
  case "$item" in settings.json|models) continue;; esac
  cp -a -- "$item" /opt/imageanonymizer/
done
chmod +x /opt/imageanonymizer/ImageAnonymizer
chown -R imageanonymizer:imageanonymizer /opt/imageanonymizer
cat > /etc/systemd/system/imageanonymizer.service <<'UNIT'
[Unit]
Description=ImageAnonymizer
After=network-online.target
Wants=network-online.target
[Service]
User=imageanonymizer
Group=imageanonymizer
WorkingDirectory=/opt/imageanonymizer
ExecStart=/opt/imageanonymizer/ImageAnonymizer --skip
Restart=on-failure
RestartSec=10
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true
ReadWritePaths=/opt/imageanonymizer
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable --now imageanonymizer.service
systemctl status imageanonymizer.service --no-pager || true
