#!/bin/sh
# Local Ubuntu x64 only. Builds in a temporary directory outside the source tree.
set -eu
umask 077
cd "$(dirname "$0")/../.."
test "$(uname -sm)" = "Linux x86_64" || { echo 'Ubuntu x64 required.' >&2; exit 1; }
base="$HOME/.local/lib/narin-pos"
if [ -e "$base" ] && [ ! -x "$base/NarinPOS" ]; then
  echo "Unexpected installation directory $base" >&2
  exit 1
fi
if pgrep -u "$(id -u)" -x NarinPOS >/dev/null; then
  echo 'Close the register before updating.' >&2
  exit 1
fi
mkdir -p "$HOME/.local/lib"
stage=$(mktemp -d "$HOME/.local/lib/.narin-build-XXXXXX")
trap 'rm -rf -- "$stage"' EXIT
dotnet publish src/Market.Desktop -c Release -r linux-x64 --self-contained true \
  -m:1 -p:BuildOffline=true -p:DebugType=None --artifacts-path "$stage/build" -o "$stage/app" "$@"
test -x "$stage/app/NarinPOS"
test -f "$stage/app/Photino.Native.so"
test -f "$stage/app/libe_sqlite3.so"
cp scripts/desktop/Apache-2.0.txt "$stage/app/"
if [ -d "$base" ]; then
  test ! -e "$base/market.db"
  mv "$base" "$stage/old"
fi
if ! mv "$stage/app" "$base"; then
  if [ -d "$stage/old" ]; then mv "$stage/old" "$base" || trap - EXIT; fi
  exit 1
fi
target="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$target"
file="$target/narin-pos-desktop.desktop"
cat >"$file" <<ENTRY
[Desktop Entry]
Type=Application
Name=Narin POS Desktop
Comment=Offline supermarket register
Exec="$base/NarinPOS"
Icon=$base/narin.png
Terminal=false
Categories=Office;Finance;
ENTRY
if command -v desktop-file-validate >/dev/null; then desktop-file-validate "$file"; fi
echo "$file"
