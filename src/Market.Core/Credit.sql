CREATE TABLE customer (id TEXT PRIMARY KEY,name TEXT NOT NULL,phone TEXT NOT NULL) STRICT;
CREATE TABLE customer_ledger (
 id TEXT PRIMARY KEY, customer TEXT NOT NULL REFERENCES customer,
 employee TEXT NOT NULL REFERENCES employee, occurred TEXT NOT NULL, day TEXT NOT NULL,
 amount INTEGER NOT NULL CHECK(amount<>0), reason TEXT NOT NULL,
 receipt TEXT UNIQUE REFERENCES receipt(id), shift_id TEXT REFERENCES shift(id),
 cash INTEGER NOT NULL DEFAULT 0 CHECK(cash>=0), card INTEGER NOT NULL DEFAULT 0 CHECK(card>=0)
) STRICT;
CREATE INDEX customer_ledger_customer ON customer_ledger(customer,occurred);
CREATE INDEX customer_ledger_shift ON customer_ledger(shift_id);
CREATE INDEX customer_ledger_day ON customer_ledger(day);
ALTER TABLE receipt ADD COLUMN customer TEXT REFERENCES customer(id);
ALTER TABLE receipt ADD COLUMN credit INTEGER NOT NULL DEFAULT 0 CHECK(credit>=0 AND credit<=total);
CREATE TABLE promotion (
 product TEXT PRIMARY KEY REFERENCES product(id), percent INTEGER NOT NULL CHECK(percent BETWEEN 1 AND 99),
 starts TEXT NOT NULL, ends TEXT NOT NULL CHECK(ends>=starts)
) STRICT;
PRAGMA user_version=5;
