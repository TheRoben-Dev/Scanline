#!/usr/bin/env bash
# Checks the desktop entry and MIME types against a real shared-mime-info + GIO setup: every game
# file type Scanline plays resolves to a MIME type that scanline.desktop lists, so a file manager
# offers Scanline for it (and it's the only handler for the types freedesktop doesn't define).
#
#   tools/release/check-desktop.sh      (needs desktop-file-utils, shared-mime-info, gio)
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
W=$(mktemp -d)
trap 'rm -rf "$W"' EXIT
desktop-file-validate "$ROOT/tools/release/scanline.desktop"
grep -qx 'Exec=scanline-app %f' "$ROOT/tools/release/scanline.desktop"
mkdir -p "$W/share/mime/packages" "$W/share/applications" "$W/bin" "$W/f"
cp /usr/share/mime/packages/freedesktop.org.xml "$W/share/mime/packages/"
cp "$ROOT/tools/release/scanline-mime.xml" "$W/share/mime/packages/scanline.xml"
update-mime-database "$W/share/mime" 2>/dev/null
cp "$ROOT/tools/release/scanline.desktop" "$W/share/applications/"
update-desktop-database "$W/share/applications"
cp "$ROOT/tools/release/scanline-app" "$W/bin/"   # GIO only lists entries whose Exec is on PATH
cd "$W/f"
printf 'PFS0' > a.nsp; echo x > a.nsz; echo x > a.xci; echo x > a.xcz; echo x > a.nro
printf 'MComprHD' > a.chd; printf 'ZISO' > a.zso; printf '\0PBP' > a.pbp; echo x > a.xiso; echo x > a.iso; echo x > a.cso
echo x > a.gba; echo x > a.gb; echo x > a.gbc; echo x > a.nds; echo 'FILE "a.bin" BINARY' > a.cue
fail=0
for f in *; do
  t=$(XDG_DATA_DIRS="$W/share" XDG_DATA_HOME="$W/none" gio info -a standard::content-type "$f" | awk '/content-type/ {print $2}')
  apps=$(PATH="$W/bin:$PATH" XDG_DATA_DIRS="$W/share" XDG_DATA_HOME="$W/none" XDG_CONFIG_HOME="$W/cfg" gio mime "$t" 2>&1 || true)
  if [[ $apps == *scanline.desktop* ]]; then
    echo "ok   $f  $t"
  else
    echo "FAIL $f  $t: scanline.desktop isn't offered"; fail=1
  fi
done
exit $fail
