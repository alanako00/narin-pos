"""Process-level recovery and local API checks. Uses only disposable data."""
from contextlib import closing
import http.cookiejar
import json
import os
from pathlib import Path
import socket
import sqlite3
import subprocess
import sys
import tempfile
from urllib import request, error
import uuid

binary = Path(os.environ.get("NARIN_TEST_ROOT", "publish/v2/linux-x64")).resolve() / "Market.Web"
process = None


def start(folder):
    global base, process, client
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    base = f"http://127.0.0.1:{port}/api/"
    client = request.build_opener(request.ProxyHandler({}), request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    process = subprocess.Popen(
        [binary], cwd=binary.parent, stdout=subprocess.PIPE, text=True,
        env={**os.environ, "NARIN_DATA": str(folder), "NARIN_PORT": str(port),
             "Logging__LogLevel__Default": "Warning", "Logging__LogLevel__Microsoft.Hosting.Lifetime": "Information"})
    for line in process.stdout:
        if "Now listening on: " + base[:-5] in line:
            return
    raise RuntimeError("Failed to start isolated register")


def stop():
    if process and process.poll() is None:
        process.kill()
        process.wait(timeout=10)


def api(path, data=None, expected=200, header=True):
    req = request.Request(base+path, None if data is None else json.dumps(data).encode(),
                          headers={"Content-Type": "application/json"})
    if header:
        req.add_header("X-Narin", "1")
    try:
        with client.open(req, timeout=10) as res:
            assert expected == res.status, path
            payload = res.read()
            return json.loads(payload) if payload else None
    except error.HTTPError as exc:
        assert expected == exc.code, (path, exc.code, exc.read())


def verify(root):
    data = root/"test"
    login = dict(name="Test", password="only-for-tests")
    start(data)
    api("products", expected=401)
    api("setup", dict(**login, store="Test", samples=True), 403, False)
    api("setup", dict(**login, store="Test", samples=True))
    item = api("products")[0]
    payment = dict(id=str(uuid.uuid4()), items=[dict(id=item["id"], price=item["price"], quantity=2)], cash=2400, card=500, discount=100)
    receipt = api("pay", payment)
    assert receipt["total"] == 2900
    stop()
    db = data/"market.db"
    # Terminate a writer with an open, uncommitted transaction after forcing WAL page spills.
    subprocess.run([sys.executable, "-c", """
import os,sqlite3,sys
con=sqlite3.connect(sys.argv[1])
assert con.execute('PRAGMA journal_mode').fetchone()[0]=='wal'
con.execute('PRAGMA cache_size=3')
con.execute('BEGIN IMMEDIATE')
con.execute('UPDATE product SET stock=0')
con.execute("INSERT INTO audit(action,occurred,detail) VALUES('Incomplete','now',hex(zeroblob(200000)))")
os._exit(0)
""", db],check=True,timeout=10)
    start(data)
    api("login",login)
    assert api("pay", payment)["id"] == receipt["id"]
    assert api("products")[0]["stock"] == item["stock"]-2
    assert len(api("receipts")) == 1
    assert not any(r["action"] == "Incomplete" for r in api("audit"))
    snapshot=api("backup",{})["path"]
    code=api("recovery-code",dict(current=login["password"],password=""))["code"]
    reset=dict(name="Test",password="long-new-password",code=code)
    api("recover",reset)
    api("products",expected=401)
    api("recover",reset,400)
    api("login",reset)
    api("team",dict(name="Staff",password="staff-password"))
    api("logout",{})
    api("login",dict(name="Staff",password="staff-password"))
    api("backup",{},403)
    api("excel/2026",expected=403)
    api("audit",expected=403)
    assert api("products")[0]["cost"] is None
    stop()
    target=root/"restore"
    subprocess.run([binary,"--restore",snapshot,target],check=True,timeout=10)
    assert subprocess.run([binary,"--restore",snapshot,target],timeout=10).returncode != 0
    start(target)
    api("login",login)
    assert api("receipts")[0]["total"] == 2900
    assert api("products")[0]["stock"] == item["stock"]-2
    stop()
    # The connection context manager commits/rolls back but leaves the file open on Windows.
    with closing(sqlite3.connect(target/"market.db")) as con:
        assert con.execute("PRAGMA integrity_check").fetchone()==("ok",)
        assert con.execute("PRAGMA foreign_key_check").fetchall()==[]
    print("Process interruption, WAL rollback, replay, session revocation, role gates and CLI recovery passed.")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="narin-recovery-") as root:
        try:
            verify(Path(root))
        finally:
            stop()
