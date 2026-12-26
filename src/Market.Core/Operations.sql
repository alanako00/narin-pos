CREATE TABLE held_sale (
 id TEXT PRIMARY KEY, employee TEXT NOT NULL REFERENCES employee,
 label TEXT NOT NULL, updated TEXT NOT NULL, items TEXT NOT NULL
) STRICT;
CREATE INDEX held_sale_employee ON held_sale(employee,updated);
CREATE TABLE supplier_ledger (
 id TEXT PRIMARY KEY, supplier TEXT NOT NULL REFERENCES supplier,
 employee TEXT NOT NULL REFERENCES employee, occurred TEXT NOT NULL,
 amount INTEGER NOT NULL CHECK(amount<>0), reason TEXT NOT NULL,
 purchase TEXT UNIQUE REFERENCES purchase(id)
) STRICT;
CREATE INDEX supplier_ledger_supplier ON supplier_ledger(supplier,occurred);
CREATE TABLE product_image (
 product TEXT PRIMARY KEY REFERENCES product(id), image BLOB NOT NULL CHECK(length(image) BETWEEN 1 AND 1048576)
) STRICT;
PRAGMA user_version=4;
