#!/bin/sh
set -eu
umask 077
cd "$(dirname "$0")"
if [ -d publish/linux-x64 ]; then cd publish/linux-x64; fi
echo 'Narin POS opens at http://127.0.0.1:5278'
echo 'Keep this window open. Press Ctrl+C here to stop the register.'
exec ./Market.Web --open
