namespace Market.Core.Infrastructure;

internal static class SettingsData
{
    internal static string? StoreName(StoreSession db) =>
        db.Connection.Value<string>("SELECT name FROM store");

    internal static int SaveSettings(StoreSession db, string description, BusinessSettings b) =>
        db.Connection.Run("""
            INSERT INTO business_settings VALUES(1,@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13)
            ON CONFLICT(singleton) DO UPDATE SET type=excluded.type,expiry_alerts=excluded.expiry_alerts,purchasing=excluded.purchasing,
              customers=excluded.customers,promotions=excluded.promotions,stocktaking=excluded.stocktaking,
              default_track_stock=excluded.default_track_stock,held_sales=excluded.held_sales,barcode_labels=excluded.barcode_labels,product_images=excluded.product_images,serial_tracking=excluded.serial_tracking,
              warranty_tracking=excluded.warranty_tracking,product_variants=excluded.product_variants,debt_reminders=excluded.debt_reminders
            """, description, b.ExpiryAlerts, b.Purchasing, b.Customers, b.Promotions, b.Stocktaking, b.DefaultTrackStock, b.HeldSales, b.BarcodeLabels, b.ProductImages, b.SerialTracking, b.WarrantyTracking, b.ProductVariants, b.DebtReminders);

    internal static byte[]? Logo(StoreSession db) =>
        db.Connection.Value<byte[]>("SELECT logo FROM receipt_settings WHERE singleton=1");

    internal static List<BusinessSettings> Settings(StoreSession db, string name, byte[]? logo) =>
        db.Connection.Query("SELECT type,expiry_alerts,purchasing,customers,promotions,stocktaking,default_track_stock,held_sales,barcode_labels,product_images,serial_tracking,warranty_tracking,product_variants,debt_reminders FROM business_settings WHERE singleton=1",
            r => new BusinessSettings(name, r.GetString(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3), r.GetBoolean(4), r.GetBoolean(5), logo,
                r.GetBoolean(6), r.GetBoolean(7), r.GetBoolean(8), r.GetBoolean(9), r.GetBoolean(10), r.GetBoolean(11), r.GetBoolean(12), r.GetBoolean(13)));

    internal static long HasSerialized(StoreSession db) =>
        db.Connection.Value<long>("SELECT EXISTS(SELECT 1 FROM product WHERE serialized=1)");

    internal static int StoreTitle(StoreSession db, string name) =>
        db.Connection.Run("UPDATE store SET name=@p0 WHERE singleton=1", name);

    internal static int StoreLogo(StoreSession db, BusinessSettings settings) =>
        db.Connection.Run("""
            INSERT INTO receipt_settings VALUES(1,'','','','',@p0)
            ON CONFLICT(singleton) DO UPDATE SET logo=excluded.logo
            """, settings.Logo);

    internal static List<ReceiptSettings> ReceiptSettings(StoreSession db) =>
        db.Connection.Query("SELECT title,address,phone,footer,logo FROM receipt_settings WHERE singleton=1",
            r => new ReceiptSettings(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : (byte[])r.GetValue(4)));

    internal static int SaveReceipt(StoreSession db, ReceiptSettings settings) =>
        db.Connection.Run("""
            INSERT INTO receipt_settings VALUES(1,@p0,@p1,@p2,@p3,@p4)
            ON CONFLICT(singleton) DO UPDATE SET title=excluded.title,address=excluded.address,phone=excluded.phone,footer=excluded.footer,logo=excluded.logo
            """, settings.Title, settings.Address, settings.Phone, settings.Footer, settings.Logo);
}
