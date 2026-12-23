CREATE TABLE store (
    singleton INTEGER PRIMARY KEY CHECK (singleton=1),
    branch TEXT UNIQUE NOT NULL,
    name TEXT NOT NULL
) STRICT;
CREATE TABLE employee (
    id TEXT PRIMARY KEY,
    name TEXT UNIQUE NOT NULL COLLATE NOCASE,
    hash TEXT NOT NULL,
    manager INTEGER NOT NULL CHECK(manager IN (0,1)),
    active INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE TABLE supplier (
    id TEXT PRIMARY KEY,
    name TEXT UNIQUE NOT NULL COLLATE NOCASE,
    phone TEXT NOT NULL
) STRICT;
CREATE TABLE product (
    id TEXT PRIMARY KEY,
    barcode TEXT UNIQUE NOT NULL,
    name TEXT NOT NULL,
    category TEXT NOT NULL,
    cost INTEGER NOT NULL CHECK(cost BETWEEN 0 AND 100000000),
    price INTEGER NOT NULL CHECK(price BETWEEN 1 AND 100000000),
    stock INTEGER NOT NULL CHECK(stock BETWEEN 0 AND 1000000),
    minimum INTEGER NOT NULL CHECK(minimum BETWEEN 0 AND 1000000),
    supplier TEXT REFERENCES supplier,
    art TEXT NOT NULL DEFAULT 'box',
    revision INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE INDEX by_name ON product(name COLLATE NOCASE);
CREATE TABLE receipt (
    number INTEGER PRIMARY KEY AUTOINCREMENT,
    id TEXT UNIQUE NOT NULL,
    branch TEXT NOT NULL REFERENCES store(branch),
    employee TEXT NOT NULL REFERENCES employee,
    original TEXT REFERENCES receipt(id),
    occurred TEXT NOT NULL,
    day TEXT NOT NULL,
    total INTEGER NOT NULL CHECK(total>0),
    cash INTEGER NOT NULL CHECK(cash>=total),
    request TEXT NOT NULL
) STRICT;
CREATE INDEX by_day ON receipt(day);
CREATE INDEX by_original ON receipt(original);
CREATE TABLE line (
    receipt TEXT REFERENCES receipt(id),
    product TEXT REFERENCES product,
    name TEXT NOT NULL,
    barcode TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK(quantity>0),
    price INTEGER NOT NULL,
    cost INTEGER NOT NULL,
    PRIMARY KEY(receipt,product)
) STRICT;
CREATE TABLE movement (
    id TEXT PRIMARY KEY,
    product TEXT NOT NULL REFERENCES product,
    employee TEXT NOT NULL REFERENCES employee,
    receipt TEXT REFERENCES receipt(id),
    occurred TEXT NOT NULL,
    delta INTEGER NOT NULL CHECK(delta!=0),
    reason TEXT NOT NULL,
    UNIQUE(receipt,product)
) STRICT;
CREATE INDEX by_product ON movement(product,occurred);
PRAGMA user_version=1;
