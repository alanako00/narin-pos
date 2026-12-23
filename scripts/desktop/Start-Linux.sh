#!/bin/sh
set -eu
umask 077
cd "$(dirname "$0")"
case "$(uname -m)" in
  x86_64) arch=x64 ;;
  aarch64|arm64) arch=arm64 ;;
  *) echo "Use a 64-bit Intel, AMD or ARM Linux computer." >&2; exit 1 ;;
esac
if [ -d publish/v3 ]; then cd publish/v3
elif [ -d app ]; then cd app; fi
exec "./linux-$arch/NarinPOS" "$@"
