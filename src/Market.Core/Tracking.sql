ALTER TABLE business_settings ADD COLUMN serial_tracking INTEGER NOT NULL DEFAULT 0 CHECK(serial_tracking IN (0,1));
ALTER TABLE product ADD COLUMN serialized INTEGER NOT NULL DEFAULT 0 CHECK(serialized=0 OR (serialized=1 AND track_stock=1 AND weighted=0));

-- An available unit has no sale. A sold unit retains its exact sale until returned.
CREATE TABLE serial_unit (
    product TEXT NOT NULL REFERENCES product,
    code TEXT NOT NULL CHECK(length(code) BETWEEN 1 AND 80),
    sale TEXT,
    PRIMARY KEY(product,code),
    FOREIGN KEY(sale,product) REFERENCES line(receipt,product)
) STRICT;
CREATE INDEX serial_available ON serial_unit(product,sale);
CREATE TABLE line_serial (
    receipt TEXT NOT NULL,
    product TEXT NOT NULL,
    code TEXT NOT NULL,
    PRIMARY KEY(receipt,product,code),
    FOREIGN KEY(receipt,product) REFERENCES line(receipt,product)
) STRICT;
CREATE INDEX serial_history ON line_serial(product,code);
CREATE TABLE invoice (
    number INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt TEXT NOT NULL UNIQUE REFERENCES receipt(id),
    employee TEXT NOT NULL REFERENCES employee,
    issued TEXT NOT NULL,
    seller TEXT NOT NULL,
    address TEXT NOT NULL,
    phone TEXT NOT NULL,
    buyer TEXT NOT NULL,
    due TEXT,
    note TEXT NOT NULL
) STRICT;
CREATE TRIGGER invoice_no_update BEFORE UPDATE ON invoice BEGIN SELECT RAISE(ABORT,'Issued invoice'); END;
CREATE TRIGGER invoice_no_delete BEFORE DELETE ON invoice BEGIN SELECT RAISE(ABORT,'Issued invoice'); END;
PRAGMA user_version=9;
