ALTER TABLE business_settings ADD COLUMN warranty_tracking INTEGER NOT NULL DEFAULT 0 CHECK(warranty_tracking IN (0,1));
ALTER TABLE business_settings ADD COLUMN product_variants INTEGER NOT NULL DEFAULT 0 CHECK(product_variants IN (0,1));
ALTER TABLE business_settings ADD COLUMN debt_reminders INTEGER NOT NULL DEFAULT 1 CHECK(debt_reminders IN (0,1));
-- Older stores could be initialized before business settings existed.
INSERT OR IGNORE INTO business_settings(singleton,type,expiry_alerts,purchasing,customers,promotions,stocktaking)
    SELECT 1,'',1,1,1,1,1 FROM store;

CREATE TABLE variant (
    product TEXT PRIMARY KEY REFERENCES product,
    family TEXT NOT NULL COLLATE NOCASE,
    choice TEXT NOT NULL COLLATE NOCASE,
    UNIQUE(family,choice)
) STRICT;

CREATE TABLE warranty_rule (
    product TEXT PRIMARY KEY REFERENCES product,
    months INTEGER NOT NULL CHECK(months BETWEEN 1 AND 120)
) STRICT;
CREATE TABLE warranty (
    receipt TEXT NOT NULL,
    product TEXT NOT NULL,
    expires TEXT NOT NULL,
    PRIMARY KEY(receipt,product),
    FOREIGN KEY(receipt,product) REFERENCES line(receipt,product)
) STRICT;
CREATE INDEX warranty_expiry ON warranty(expires);

CREATE TABLE debt_reminder (
    receipt TEXT PRIMARY KEY REFERENCES receipt(id),
    due TEXT NOT NULL
) STRICT;
CREATE INDEX credit_sales ON receipt(customer,number DESC) WHERE original IS NULL AND credit>0;
PRAGMA user_version=10;
