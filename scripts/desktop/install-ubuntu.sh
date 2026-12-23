#!/bin/sh
# Register the application in this user's menu. Keep the release in place.
set -eu
cd "$(dirname "$0")"
if [ -d ../../publish/v3/linux-x64 ]; then cd ../../publish/v3
elif [ -d app ]; then cd app; fi
case "$(uname -m)" in
  x86_64) arch=x64 ;;
  aarch64|arm64) arch=arm64 ;;
  *) exit 1 ;;
esac
base="$(pwd)/linux-$arch"
test -x "$base/NarinPOS"
target="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$target"
cat >"$target/narin-pos-desktop.desktop" <<ENTRY
[Desktop Entry]
Type=Application
Name=Narin POS Desktop
Comment=Offline supermarket register
Exec="$base/NarinPOS"
Icon=$base/narin.png
Terminal=false
Categories=Office;Finance;
ENTRY
if command -v desktop-file-validate >/dev/null; then
  desktop-file-validate "$target/narin-pos-desktop.desktop"
fi
echo "$target/narin-pos-desktop.desktop"
