CREATE TABLE business_settings (
 singleton INTEGER PRIMARY KEY CHECK(singleton=1), type TEXT NOT NULL,
 expiry_alerts INTEGER NOT NULL CHECK(expiry_alerts IN(0,1)),
 purchasing INTEGER NOT NULL CHECK(purchasing IN(0,1)),
 customers INTEGER NOT NULL CHECK(customers IN(0,1)),
 promotions INTEGER NOT NULL CHECK(promotions IN(0,1)),
 stocktaking INTEGER NOT NULL CHECK(stocktaking IN(0,1))
) STRICT;
ALTER TABLE product ADD COLUMN unit_label TEXT NOT NULL DEFAULT '';
ALTER TABLE product ADD COLUMN track_stock INTEGER NOT NULL DEFAULT 1 CHECK(track_stock IN(0,1));
ALTER TABLE line ADD COLUMN unit_label TEXT NOT NULL DEFAULT '';
PRAGMA user_version=7;
