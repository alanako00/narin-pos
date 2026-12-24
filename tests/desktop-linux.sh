#!/usr/bin/env bash
# Usage: xvfb-run -a -s "-screen 0 1440x900x24" bash tests/desktop-linux.sh
set -euo pipefail
: "${DISPLAY:?Run in Xvfb}"
[[ ${XAUTHORITY:-} == *xvfb-run* ]] || { echo 'Refusing to send input outside xvfb-run'; exit 2; }
app=$(realpath "${1:-$HOME/.local/lib/narin-pos/NarinPOS}")
D=$(mktemp -d /tmp/narin-desktop-XXXXXX)
echo "Desktop test files $D"
export NARIN_DATA=$D/db XDG_CACHE_HOME=$D/cache XDG_CONFIG_HOME=$D/config XDG_DATA_HOME=$D/data GDK_BACKEND=x11
export HOME=$D
mkdir -p "$D/Documents"
start(){
  "$app" >>"$D/log" 2>&1 &
  pid=$!
  sleep 3
  win=$(xdotool search --name 'Narin POS'|tail -1)
  xdotool windowfocus "$win"
}
snap(){
  sleep 0.6
  python3 -c "import gi;gi.require_version('Gdk','3.0');from gi.repository import Gdk;w=Gdk.get_default_root_window(); Gdk.pixbuf_get_from_window(w,0,0,1200,760).savev('$D/$1.png','png',[],[])"
}
key(){ xdotool key --delay 90 "$@"; }
typein(){ xdotool type --delay 18 "$1"; }
click(){ xdotool mousemove "$1" "$2" click 1; }
trap 'kill "$pid" 2>/dev/null || true; tail -c 700 "$D/log"' EXIT
start
# Send the physical keycode to avoid synthesized Alt on XKB multimedia levels.

typein 'Narin Market'
key Tab
typein Owner
key Tab
typein Temporary123
key Tab space Tab Return
sleep 1
snap shop
typein 1001
key Return
sleep 0.4
python3 - <<'PYKEY'
import ctypes as c
x=c.CDLL('libX11.so.6')
xt=c.CDLL('libXtst.so.6')
x.XOpenDisplay.restype=c.c_void_p
d=c.c_void_p(x.XOpenDisplay(None))
for down in (1,0):
    xt.XTestFakeKeyEvent(d,70,down,0)
x.XSync(d,0)
PYKEY
snap f4
key Return
sleep 0.6
snap receipt
python3 - "$pid" <<'PY'
import sys,os,sqlite3,pathlib
p=pathlib.Path('/proc',sys.argv[1])
fds={os.readlink(f) for f in (p/'fd').iterdir() if f.is_symlink()}
for t in ('tcp','tcp6'):
    for row in (p/'net'/t).read_text().splitlines()[1:]:
        cols=row.split()
        assert not (cols[3]=='0A' and 'socket:['+cols[9]+']' in fds)
db=sqlite3.connect(os.environ['NARIN_DATA']+'/market.db')
assert db.execute('select total from receipt').fetchall()==[(1500,)]
assert db.execute("select stock from product where barcode='1001'").fetchone()==(31,)
PY
key Escape
click 78 448
sleep 0.5
for kind in xlsx pdf; do
  if [ "$kind" = pdf ]; then click 595 194; else click 501 194; fi
  sleep 1
  key ctrl+a
  typein "$D/report.$kind"
  sleep 0.5
  click 1040 798
  sleep 0.8
  snap "$kind"
done
click 85 571
sleep 0.4
click 538 503
snap backup
kill -KILL "$pid"
wait "$pid" || true
start
snap restarted
click 834 358
key ctrl+a
typein Owner
key Tab
typein Temporary123
key Return
sleep 1
click 83 202
snap history
python3 - "$D" <<'PY'
from pathlib import Path
import sqlite3,sys,zipfile
d=Path(sys.argv[1])
db=sqlite3.connect(d/'db/market.db')
assert db.execute('pragma integrity_check').fetchone()==('ok',)
assert db.execute('select total from receipt').fetchall()==[(1500,)]
assert (d/'report.pdf').read_bytes()[:5]==b'%PDF-'
assert zipfile.ZipFile(d/'report.xlsx').testzip() is None
assert list((d/'db/backups').glob('manual*.db'))
PY
"$app" --restore "$D"/db/backups/manual*.db "$D/recovery"
python3 - "$D" <<'PY'
import sqlite3,sys
assert sqlite3.connect(sys.argv[1]+'/recovery/market.db').execute('select total from receipt').fetchall()==[(1500,)]
print('Desktop smoke passed')
PY
click 1110 39
key End Return
snap arabic
click 99 40
key Home Down Return
snap sorani
python3 - "$D" <<'PY'
from pathlib import Path
import json,sys
d=Path(sys.argv[1])
assert json.loads((d/'db/desktop.json').read_text())['language']=='ckb'
print('Language preference saved')
PY
