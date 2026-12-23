#!/bin/sh
set -eu
umask 077
cd "$(dirname "$0")"
case "$(uname -m)" in
  arm64) arch=arm64 ;;
  x86_64)
    arch=x64
    if [ "$(sysctl -n hw.optional.arm64 2>/dev/null || true)" = 1 ]; then arch=arm64; fi ;;
  *) echo "This Mac requires an Apple silicon or Intel 64-bit processor."; exit 1 ;;
esac
exec open "app/osx-$arch/Narin POS.app"
