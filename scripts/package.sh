#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
for rid in linux-x64 win-x64; do
  dotnet publish src/Market.Web -c Release -r "$rid" --self-contained true -m:1 -p:BuildOffline=true -o "$PWD/publish/$rid" "$@"
  cp README.md "publish/$rid/README.txt"
done
cp start.sh publish/linux-x64/
cp scripts/Start-Narin.cmd publish/win-x64/
(cd publish && tar -czf Narin-Ubuntu-x64.tar.gz linux-x64 && zip -qr Narin-Windows-x64.zip win-x64)
