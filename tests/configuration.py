"""Publisher workstation integration test. Uses the issuer key only for disposable store identities."""
from contextlib import closing
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import tempfile
import uuid

from recovery import api, binary, start, stop


def issuer(*args):
    subprocess.run(["dotnet", os.environ["NARIN_TEST_ISSUER"], *args],
                   check=True, stdout=subprocess.DEVNULL, timeout=20)


def verify(root):
    owner = dict(name="Owner", password="local-test-only")
    worker = dict(name="Worker", password="staff-test-only")
    a, b = root/"A", root/"B"

    def request(name):
        state = api("configuration")
        target = root/(name+".request.json")
        target.write_text(json.dumps(dict(identity=state["identity"], revision=state["revision"])), encoding="utf-8")
        return target

    def issue(name, package):
        draft, signed = root/(name+".draft.json"), root/(name+".signed.json")
        issuer("draft", request(name), package, draft)
        issuer("sign", draft, signed)
        issuer("verify", signed)
        return signed

    def apply(file, expected=200):
        api("configuration/import", dict(document=file.read_text(encoding="utf-8")), expected)

    start(a)
    api("setup", dict(**owner, store="A", samples=True))
    first = issue("A1", "mobile")
    apply(first)
    assert api("configuration")["revision"] == 1
    apply(first, 400)
    employee = api("team", worker)
    api("roles", dict(name="Till", permissions=["checkout"]))
    api("roles/assign", dict(employee=employee["id"], role="Till"))
    product = api("products")[0]
    items = [dict(id=product["id"], price=product["price"], quantity=1)]
    held = api("held", dict(label="Pending", items=items))["id"]
    supplier = api("suppliers", dict(name="Supplier", phone=""))["id"]
    api("orders", dict(id=str(uuid.uuid4()), supplier=supplier, items=[
        dict(product=product["id"], quantity=2, cost=500)]))
    order = api("orders")[0]["id"]
    second = issue("A2", "custom")
    apply(second)
    for path in ("dashboard", "reports/2026", "invoices", "stocktakes", "customers",
                 "promotions", "products/template", "serials/"+product["id"]):
        api(path, expected=403)
    api("held", dict(label="Blocked", items=items), 403)
    assert api("held")[0]["id"] == held
    api("orders/"+order+"/true", {})
    assert api("supplier-balances")[0]["balance"] == 1000
    api("supplier-payment", dict(supplier=supplier, amount=1000, reason="Final"))
    api("supplier-balances", expected=403)
    sale = api("pay", dict(id=str(uuid.uuid4()), items=items, held=held, cash=product["price"]))
    assert sale["total"] == product["price"]
    api("held", expected=403)
    api("configuration/import", dict(document="{}"), 400)
    api("logout", {})
    api("login", worker)
    assert api("state")["access"]["role"] == "Till"
    api("configuration", expected=403)
    apply(first, 403)
    api("roles", dict(name="Admin", permissions=["products"]), 403)
    api("roles/assign", dict(employee=employee["id"], role=None), 403)
    api("products", product, 403)
    stop()

    start(b)
    api("setup", dict(**owner, store="B", samples=False))
    apply(first, 400)
    apply(issue("B1", "grocery"))
    access = api("state")["access"]
    assert access["package"] == "grocery" and "invoices" not in access["actions"]
    assert api("products") == [] and api("receipts") == []
    assert api("configuration")["roles"] == []
    stop()

    start(a)
    api("login", owner)
    assert api("state")["access"]["package"] == "custom"
    apply(first, 400)
    rollback = root/"rollback.json"
    issuer("rollback", first, request("A3"), rollback)
    apply(rollback)
    state = api("configuration")
    assert state["package"] == "mobile" and state["history"][0]["rollbackOf"] == 1
    assert api("products")[0]["stock"] == product["stock"] + 1
    assert api("supplier-balances")[0]["balance"] == 0
    snapshot = api("backup", {})["path"]
    stop()

    target = root/"restored"
    subprocess.run([binary, "--restore", snapshot, target], check=True, timeout=20)
    start(target)
    api("login", owner)
    assert api("configuration")["revision"] == 3
    assert api("receipts")[0]["total"] == product["price"]
    assert api("configuration")["assignments"][0]["role"] == "Till"
    stop()
    for folder in (a, b, target):
        with closing(sqlite3.connect(folder/"market.db")) as db:
            assert db.execute("PRAGMA integrity_check").fetchone() == ("ok",)
            assert not db.execute("PRAGMA foreign_key_check").fetchall()
    print("Two independent stores, signed packages, role restrictions, settlements, rollback and restore passed.")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="narin-config-") as folder:
        try:
            verify(Path(folder))
        finally:
            stop()
