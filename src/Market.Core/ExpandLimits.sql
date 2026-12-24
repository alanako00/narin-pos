-- The caller disables foreign-key enforcement outside the transaction and
-- verifies all references before committing this table rebuild.
CREATE TABLE product_expanded (
    id TEXT PRIMARY KEY,
    barcode TEXT UNIQUE NOT NULL,
    name TEXT NOT NULL,
    category TEXT NOT NULL,
    cost INTEGER NOT NULL CHECK(cost BETWEEN 0 AND 500000000),
    price INTEGER NOT NULL CHECK(price BETWEEN 1 AND 500000000),
    stock INTEGER NOT NULL CHECK(stock BETWEEN 0 AND 10000000),
    minimum INTEGER NOT NULL CHECK(minimum BETWEEN 0 AND 10000000),
    supplier TEXT REFERENCES supplier,
    art TEXT NOT NULL DEFAULT 'box',
    revision INTEGER NOT NULL DEFAULT 1,
    brand TEXT NOT NULL DEFAULT '',
    weighted INTEGER NOT NULL DEFAULT 0 CHECK(weighted IN (0,1)),
    expiry TEXT
) STRICT;
INSERT INTO product_expanded(rowid,id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision,brand,weighted,expiry)
SELECT rowid,id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision,brand,weighted,expiry FROM product;
DROP TABLE product;
ALTER TABLE product_expanded RENAME TO product;
CREATE INDEX by_name ON product(name COLLATE NOCASE);
CREATE INDEX product_expiry ON product(expiry) WHERE expiry IS NOT NULL;
CREATE INDEX stock_alert ON product(stock) WHERE stock<=minimum;
PRAGMA user_version=3;
