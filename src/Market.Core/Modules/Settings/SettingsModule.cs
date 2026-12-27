using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Settings;

internal sealed class SettingsModule(StoreDatabase store) : ISettings, ISettingsSetup
{
    public string? StoreName()
    {
        using var db = store.Open();
        return db.Value<string>("SELECT name FROM store");
    }

    public void SaveBusiness(SqliteConnection db,BusinessSettings b)
    {
        string description=string.IsNullOrWhiteSpace(b.Type)?"":Required(b.Type,80);
        db.Run("""
            INSERT INTO business_settings VALUES(1,@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13)
            ON CONFLICT(singleton) DO UPDATE SET type=excluded.type,expiry_alerts=excluded.expiry_alerts,purchasing=excluded.purchasing,
              customers=excluded.customers,promotions=excluded.promotions,stocktaking=excluded.stocktaking,
              default_track_stock=excluded.default_track_stock,held_sales=excluded.held_sales,barcode_labels=excluded.barcode_labels,product_images=excluded.product_images,serial_tracking=excluded.serial_tracking,
              warranty_tracking=excluded.warranty_tracking,product_variants=excluded.product_variants,debt_reminders=excluded.debt_reminders
            """,description,b.ExpiryAlerts,b.Purchasing,b.Customers,b.Promotions,b.Stocktaking,b.DefaultTrackStock,b.HeldSales,b.BarcodeLabels,b.ProductImages,b.SerialTracking,b.WarrantyTracking,b.ProductVariants,b.DebtReminders);
    }
    public BusinessSettings GetBusinessSettings()
    {
        using var db=store.Open();
        string name=db.Value<string>("SELECT name FROM store")??"";
        var logo=db.Value<byte[]>("SELECT logo FROM receipt_settings WHERE singleton=1");
        return db.Query("SELECT type,expiry_alerts,purchasing,customers,promotions,stocktaking,default_track_stock,held_sales,barcode_labels,product_images,serial_tracking,warranty_tracking,product_variants,debt_reminders FROM business_settings WHERE singleton=1",
            r=>new BusinessSettings(name,r.GetString(0),r.GetBoolean(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),logo,
                r.GetBoolean(6),r.GetBoolean(7),r.GetBoolean(8),r.GetBoolean(9),r.GetBoolean(10),r.GetBoolean(11),r.GetBoolean(12),r.GetBoolean(13)))
            .SingleOrDefault()??new BusinessSettings(name,Logo:logo);
    }
    public void SetBusinessSettings(string user,BusinessSettings settings)=>store.Write(db=>{
        RequireOwner(db,user);
        if(!settings.SerialTracking && db.Value<long>("SELECT EXISTS(SELECT 1 FROM product WHERE serialized=1)")!=0)
            throw new StoreError("Turn off tracking for each serialized product in Inventory first.");
        if(settings.Logo is {Length:<1 or >1048576})throw new StoreError("Image must be smaller than 1 MB.");
        db.Run("UPDATE store SET name=@p0 WHERE singleton=1",Required(settings.Name));
        SaveBusiness(db,settings);
        db.Run("""
            INSERT INTO receipt_settings VALUES(1,'','','','',@p0)
            ON CONFLICT(singleton) DO UPDATE SET logo=excluded.logo
            """,settings.Logo);
        store.Audit(db,user,"Business settings",settings.Type??"");
        return true;
    });

    public ReceiptSettings GetReceiptSettings(string user)
    {
        using var db=store.Open();Authorize(db,user);
        return db.Query("SELECT title,address,phone,footer,logo FROM receipt_settings WHERE singleton=1",
            r=>new ReceiptSettings(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.IsDBNull(4)?null:(byte[])r.GetValue(4)))
            .SingleOrDefault()??new ReceiptSettings();
    }
    public void SetReceiptSettings(string user,ReceiptSettings settings)=>store.Write(db=>{
        RequireOwner(db,user);
        string Clean(string value,int limit)
        {
            if(string.IsNullOrWhiteSpace(value))return "";
            return Required(value,limit);
        }
        if(settings.Logo is {Length: <1 or >1048576})throw new StoreError("Image must be smaller than 1 MB.");
        db.Run("""
            INSERT INTO receipt_settings VALUES(1,@p0,@p1,@p2,@p3,@p4)
            ON CONFLICT(singleton) DO UPDATE SET title=excluded.title,address=excluded.address,phone=excluded.phone,footer=excluded.footer,logo=excluded.logo
            """,Clean(settings.Title,80),Clean(settings.Address,160),Clean(settings.Phone,60),Clean(settings.Footer,160),settings.Logo);
        store.Audit(db,user,"Receipt settings","Updated");
        return true;
    });
}
