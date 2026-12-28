namespace Market.Core.Infrastructure;

internal static class ProductsData
{
    internal static ExpirySummary ExpiryCounts(StoreSession db, string today, string soon) =>
        db.Connection.Query("""
            SELECT COUNT(*) FILTER (WHERE expiry < @p0), COUNT(*) FILTER (WHERE expiry >= @p0)
            FROM product WHERE stock > 0 AND expiry <= @p1
            """, r => new ExpirySummary(r.GetInt32(0), r.GetInt32(1)), today, soon).Single();

    const string ProductColumns = """
        SELECT id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision,brand,weighted,
               expiry,unit_label,track_stock,serialized
        """;

    // Skip optional joins for stores that have neither variants nor warranty terms.
    // The caller holds a read snapshot across the settings and product queries.
    internal static List<Product> Catalog(StoreSession db, bool manager)
    {
        var options = db.Connection.Value<long>(
            "SELECT product_variants OR warranty_tracking FROM business_settings WHERE singleton=1") == 1;
        var sql = options ? ProductColumns + """
            , v.family,v.choice,COALESCE(w.months,0)
            FROM product p LEFT JOIN business_settings b ON b.singleton=1
            LEFT JOIN variant v ON v.product=p.id AND b.product_variants=1
            LEFT JOIN warranty_rule w ON w.product=p.id AND b.warranty_tracking=1 ORDER BY p.rowid
            """ : ProductColumns + " FROM product ORDER BY rowid";
        return db.Connection.Query(sql, r => new Product(
            r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
            manager ? r.GetInt64(4) : null, r.GetInt64(5), r.GetInt32(6), r.GetInt32(7),
            manager && !r.IsDBNull(8) ? r.GetString(8) : null, r.GetString(9), r.GetInt32(10), r.GetString(11),
            r.GetBoolean(12), r.IsDBNull(13) ? null : r.GetString(13), UnitLabel: r.GetString(14),
            TrackStock: r.GetBoolean(15), Serialized: r.GetBoolean(16),
            Family: options && !r.IsDBNull(17) ? r.GetString(17) : null,
            Choice: options && !r.IsDBNull(18) ? r.GetString(18) : null,
            WarrantyMonths: options ? r.GetInt32(19) : 0));
    }

    internal static string? Supplier(StoreSession db, string product) =>
        db.Connection.Value<string>("SELECT supplier FROM product WHERE id=@p0", product);

    internal static long Stock(StoreSession db, Product p) =>
        db.Connection.Value<long>("SELECT stock FROM product WHERE id=@p0", p.Id);

    internal static long Serialized(StoreSession db, Product p) =>
        db.Connection.Value<long>("SELECT serialized FROM product WHERE id=@p0", p.Id);

    internal static int UpdateProduct(StoreSession db, Product p) =>
        db.Connection.Run("""
            UPDATE product SET name=@p0,barcode=@p1,category=@p2,cost=@p3,price=@p4,stock=@p5,
                minimum=@p6,supplier=@p7,brand=@p10,expiry=@p11,unit_label=@p13,revision=revision+1 WHERE id=@p8 AND revision=@p9 AND weighted=@p12 AND track_stock=@p14
            """, p.Name, p.Barcode, p.Category, p.Cost, p.Price,
            p.Stock, p.Minimum, p.Supplier, p.Id, p.Revision, p.Brand, p.Expiry, p.Weighted, p.UnitLabel, p.TrackStock);

    internal static int InsertProduct(StoreSession db, string id, Product p, string art) =>
        db.Connection.Run("""
            INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum,supplier,art,brand,weighted,expiry,unit_label,track_stock)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14)
            """, id, p.Barcode, p.Name, p.Category,
            p.Cost, p.Price, p.Stock, p.Minimum, p.Supplier, art, p.Brand, p.Weighted, p.Expiry, p.UnitLabel, p.TrackStock);

    internal static int RenameGroup(StoreSession db, string field, string after, string before) =>
        db.Connection.Run(field switch
        {
            "brand" => "UPDATE product SET brand=@p0,revision=revision+1 WHERE brand=@p1",
            "category" => "UPDATE product SET category=@p0,revision=revision+1 WHERE category=@p1",
            _ => throw new StoreError("Unknown field.")
        },
            after, before);

    internal static byte[]? Image(StoreSession db, string product) =>
        db.Connection.Value<byte[]>("SELECT image FROM product_image WHERE product=@p0", product);

    internal static long ProductCount(StoreSession db, string product) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE id=@p0", product);

    internal static int RemoveImage(StoreSession db, string product) =>
        db.Connection.Run("DELETE FROM product_image WHERE product=@p0", product);

    internal static int StoreImage(StoreSession db, string product, byte[]? image) =>
        db.Connection.Run("INSERT INTO product_image VALUES(@p0,@p1) ON CONFLICT(product) DO UPDATE SET image=excluded.image", product, image);

    internal static long VariantExists(StoreSession db, string family, string choice, VariantInput input) =>
        db.Connection.Value<long>("SELECT EXISTS(SELECT 1 FROM variant WHERE family=@p0 AND choice=@p1 AND product IS NOT @p2)",
            family, choice, input.Product);

    internal static long TrackedCount(StoreSession db, string id) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE id=@p0 AND track_stock=1", id);

    internal static string? OldVariantName(StoreSession db, string id) =>
        db.Connection.Value<string>("""
            SELECT v.family || ' · ' || v.choice FROM variant v JOIN product p ON p.id=v.product
            WHERE v.product=@p0 AND p.name=v.family || ' · ' || v.choice
            """, id);

    internal static int RenameProduct(StoreSession db, string name, string id) =>
        db.Connection.Run("UPDATE product SET name=@p0 WHERE id=@p1", name, id);

    internal static int SaveVariant(StoreSession db, string id, string family, string choice) =>
        db.Connection.Run("""
            INSERT INTO variant(product,family,choice) VALUES(@p0,@p1,@p2)
            ON CONFLICT(product) DO UPDATE SET family=excluded.family,choice=excluded.choice
            """, id, family, choice);

    internal static int TouchRevision(StoreSession db, string id) =>
        db.Connection.Run("UPDATE product SET revision=revision+1 WHERE id=@p0", id);

    internal static int UnlinkVariant(StoreSession db, string product) =>
        db.Connection.Run("DELETE FROM variant WHERE product=@p0", product);
}
