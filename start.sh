#!/bin/sh
set -eu
umask 077
exec "$HOME/.local/lib/narin-pos/NarinPOS" "$@"
