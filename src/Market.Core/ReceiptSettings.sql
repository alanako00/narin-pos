CREATE TABLE receipt_settings (
 singleton INTEGER PRIMARY KEY CHECK(singleton=1), title TEXT NOT NULL,
 address TEXT NOT NULL, phone TEXT NOT NULL, footer TEXT NOT NULL,
 logo BLOB CHECK(logo IS NULL OR length(logo) BETWEEN 1 AND 1048576)
) STRICT;
CREATE TABLE stocktake (
 id TEXT PRIMARY KEY,employee TEXT NOT NULL REFERENCES employee,occurred TEXT NOT NULL
) STRICT;
CREATE TABLE stocktake_line (
 stocktake TEXT NOT NULL REFERENCES stocktake(id),product TEXT NOT NULL REFERENCES product(id),
 barcode TEXT NOT NULL,name TEXT NOT NULL,previous INTEGER NOT NULL,actual INTEGER NOT NULL,
 weighted INTEGER NOT NULL,cost INTEGER NOT NULL,value INTEGER NOT NULL,
 PRIMARY KEY(stocktake,product)
) STRICT;
PRAGMA user_version=6;
