ALTER TABLE business_settings ADD COLUMN default_track_stock INTEGER NOT NULL DEFAULT 1 CHECK(default_track_stock IN(0,1));
ALTER TABLE business_settings ADD COLUMN held_sales INTEGER NOT NULL DEFAULT 1 CHECK(held_sales IN(0,1));
ALTER TABLE business_settings ADD COLUMN barcode_labels INTEGER NOT NULL DEFAULT 1 CHECK(barcode_labels IN(0,1));
ALTER TABLE business_settings ADD COLUMN product_images INTEGER NOT NULL DEFAULT 1 CHECK(product_images IN(0,1));
PRAGMA user_version=8;
