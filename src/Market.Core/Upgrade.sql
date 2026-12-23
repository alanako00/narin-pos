-- Version one used manager=1 for the sole owner. Retain the owner bit.
ALTER TABLE employee ADD COLUMN supervisor INTEGER NOT NULL DEFAULT 0 CHECK(supervisor IN (0,1));
ALTER TABLE employee ADD COLUMN recovery TEXT;
ALTER TABLE employee ADD COLUMN epoch INTEGER NOT NULL DEFAULT 0;
ALTER TABLE product ADD COLUMN brand TEXT NOT NULL DEFAULT '';
ALTER TABLE product ADD COLUMN weighted INTEGER NOT NULL DEFAULT 0 CHECK(weighted IN (0,1));
ALTER TABLE product ADD COLUMN expiry TEXT;
CREATE INDEX product_expiry ON product(expiry) WHERE expiry IS NOT NULL;
CREATE INDEX stock_alert ON product(stock) WHERE stock<=minimum;
CREATE TABLE shift (
 id TEXT PRIMARY KEY, employee TEXT NOT NULL REFERENCES employee,
 day TEXT NOT NULL, opened TEXT NOT NULL, opening INTEGER NOT NULL CHECK(opening>=0),
 closed TEXT, counted INTEGER CHECK(counted>=0), closed_by TEXT REFERENCES employee
) STRICT;
CREATE UNIQUE INDEX active_shift ON shift(employee) WHERE closed IS NULL;
CREATE INDEX shift_day ON shift(day);
ALTER TABLE receipt ADD COLUMN shift_id TEXT REFERENCES shift;
ALTER TABLE receipt ADD COLUMN discount INTEGER NOT NULL DEFAULT 0 CHECK(discount>=0);
-- Legacy cash is total tendered including card. Keep its existing change constraint.
ALTER TABLE receipt ADD COLUMN card INTEGER NOT NULL DEFAULT 0 CHECK(card BETWEEN 0 AND total);
CREATE INDEX receipt_shift ON receipt(shift_id);
ALTER TABLE line ADD COLUMN net INTEGER NOT NULL DEFAULT 0 CHECK(net>=0);
ALTER TABLE line ADD COLUMN basis INTEGER NOT NULL DEFAULT 0 CHECK(basis>=0);
UPDATE line SET net=quantity*price,basis=quantity*cost;
CREATE INDEX line_product ON line(product);
CREATE TABLE expense (
 id TEXT PRIMARY KEY, employee TEXT NOT NULL REFERENCES employee,
 day TEXT NOT NULL, occurred TEXT NOT NULL, reason TEXT NOT NULL, amount INTEGER NOT NULL CHECK(amount>0),
 shift_id TEXT REFERENCES shift
) STRICT;
CREATE INDEX expense_day ON expense(day);
CREATE INDEX expense_shift ON expense(shift_id);
CREATE TABLE purchase (
 number INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE,
 supplier TEXT NOT NULL REFERENCES supplier, employee TEXT NOT NULL REFERENCES employee,
 created TEXT NOT NULL, state TEXT NOT NULL CHECK(state IN ('Pending','Received','Cancelled')),
 completed TEXT, completed_by TEXT REFERENCES employee
) STRICT;
CREATE TABLE purchase_item (
 purchase_id TEXT NOT NULL REFERENCES purchase(id), product TEXT NOT NULL REFERENCES product,
 quantity INTEGER NOT NULL CHECK(quantity>0), cost INTEGER NOT NULL CHECK(cost>=0), expiry TEXT,
 PRIMARY KEY(purchase_id,product)
) STRICT;
CREATE TABLE audit (
 number INTEGER PRIMARY KEY, employee TEXT REFERENCES employee, occurred TEXT NOT NULL,
 action TEXT NOT NULL, detail TEXT NOT NULL
) STRICT;
CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit BEGIN SELECT RAISE(ABORT,'Immutable audit'); END;
CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit BEGIN SELECT RAISE(ABORT,'Immutable audit'); END;
CREATE INDEX movement_time ON movement(occurred);
CREATE INDEX audit_time ON audit(occurred);
PRAGMA user_version=2;
