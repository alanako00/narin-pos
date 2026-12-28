using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Market.Core.Infrastructure;

internal static class SalesData
{
    const string Headers = """
        SELECT r.number,r.id,e.name,r.occurred,r.total,r.cash-r.card-r.credit,o.number,r.discount,r.card,
        COALESCE((SELECT SUM(total) FROM receipt f WHERE f.original=r.id),0),
        COALESCE((SELECT SUM(card) FROM receipt f WHERE f.original=r.id),0),r.customer,r.credit,
        (SELECT name FROM customer WHERE id=r.customer)
        FROM receipt r JOIN employee e ON e.id=r.employee
        LEFT JOIN receipt o ON o.id=r.original
        """;

    static Receipt Header(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2),
        r.GetString(3), r.GetInt64(4), r.GetInt64(5), r.IsDBNull(6) ? null : r.GetInt64(6),
        null, r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10),
        r.IsDBNull(11) ? null : r.GetString(11), r.GetInt64(12), r.IsDBNull(13) ? null : r.GetString(13));

    const string InvoiceQuery = """
        SELECT i.number,i.receipt,r.number,i.issued,i.seller,i.address,i.phone,i.buyer,i.due,i.note,r.total
        FROM invoice i JOIN receipt r ON r.id=i.receipt
        """;

    static InvoiceHeader ReadInvoice(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5),
            r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.GetInt64(10));

    internal static List<Receipt> Recent(StoreSession db) =>
        db.Connection.Query(Headers + " ORDER BY r.number DESC LIMIT 100", Header);

    internal static List<Receipt> ByNumber(StoreSession db, long? number) =>
        db.Connection.Query(Headers + " WHERE r.number=@p0", Header, number);

    internal static List<Receipt> ById(StoreSession db, string id) =>
        db.Connection.Query(Headers + " WHERE r.id=@p0", Header, id);

    internal static List<SoldItem> ReceiptItems(StoreSession db, string id) =>
        db.Connection.Query("""
            SELECT a.product,a.name,a.barcode,a.quantity,a.price,COALESCE(SUM(b.quantity),0),
              a.net,p.weighted,COALESCE(SUM(b.net),0),a.unit_label,w.expires
            FROM line a JOIN product p ON p.id=a.product
            LEFT JOIN warranty w ON w.receipt=a.receipt AND w.product=a.product
            LEFT JOIN receipt f ON f.original=a.receipt
            LEFT JOIN line b ON b.receipt=f.id AND b.product=a.product
            WHERE a.receipt=@p0 GROUP BY a.rowid ORDER BY a.rowid
            """, r => new SoldItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3),
                    r.GetInt64(4), r.GetInt32(5), r.GetInt64(6), r.GetBoolean(7), r.GetInt64(8), r.GetString(9),
                    WarrantyUntil: r.IsDBNull(10) ? null : r.GetString(10)), id);

    internal static List<(string Product, string Code, bool Available)> ReceiptSerials(StoreSession db, string id) =>
        db.Connection.Query("""
            SELECT l.product,l.code,u.sale=l.receipt FROM line_serial l
            LEFT JOIN serial_unit u ON u.product=l.product AND u.code=l.code
            WHERE l.receipt=@p0 ORDER BY l.rowid
            """, r => (Product: r.GetString(0), Code: r.GetString(1), Available: !r.IsDBNull(2) && r.GetBoolean(2)), id);

    internal static List<(string Name, string Barcode, long Price, long Cost, bool Weighted, string? Expiry, bool TrackStock, string UnitLabel)> ProductForSale(StoreSession db, Item item) =>
        db.Connection.Query("""
            SELECT name,barcode,price,cost,weighted,expiry,track_stock,unit_label,v.choice
            FROM product p LEFT JOIN variant v ON v.product=p.id AND EXISTS(
                SELECT 1 FROM business_settings WHERE product_variants=1)
            WHERE p.id=@p0
            """,
            r => (Name: Product.VariantName(r.GetString(0), r.IsDBNull(8) ? null : r.GetString(8)), Barcode: r.GetString(1), Price: r.GetInt64(2), Cost: r.GetInt64(3),
            Weighted: r.GetBoolean(4), Expiry: r.IsDBNull(5) ? null : r.GetString(5), TrackStock: r.GetBoolean(6), UnitLabel: r.GetString(7)), item.Id);

    internal static List<(long Cost, long Basis)> OriginalCost(StoreSession db, Item item, Receipt original) =>
        db.Connection.Query("SELECT cost,basis FROM line WHERE product=@p0 AND receipt=@p1",
            r => (Cost: r.GetInt64(0), Basis: r.GetInt64(1)), item.Id, original.Id);

    internal static long TracksStock(StoreSession db, Item item) =>
        db.Connection.Value<long>("SELECT track_stock FROM product WHERE id=@p0", item.Id);

    internal static List<Promotion> Promotions(StoreSession db) =>
        db.Connection.Query("SELECT product,percent,starts,ends FROM promotion",
            r => new Promotion(r.GetString(0), r.GetInt32(1), r.GetString(2), r.GetString(3)));

    internal static int SavePromotion(StoreSession db, Promotion promotion) =>
        db.Connection.Run("INSERT INTO promotion VALUES(@p0,@p1,@p2,@p3) ON CONFLICT(product) DO UPDATE SET percent=excluded.percent,starts=excluded.starts,ends=excluded.ends",
            promotion.Product, promotion.Percent, promotion.Starts, promotion.Ends);

    internal static int RemovePromotion(StoreSession db, string product) =>
        db.Connection.Run("DELETE FROM promotion WHERE product=@p0", product);

    internal static long Offer(StoreSession db, SaleLine line, string day) =>
        db.Connection.Value<long>("SELECT percent FROM promotion WHERE product=@p0 AND starts<=@p1 AND ends>=@p1", line.Id, day);

    internal static List<HeldSale> HeldSales(StoreSession db, string user) =>
        db.Connection.Query("SELECT id,label,updated,items FROM held_sale WHERE employee=@p0 ORDER BY updated DESC",
            r => new HeldSale(r.GetString(0), r.GetString(1), r.GetString(2), JsonSerializer.Deserialize<Item[]>(r.GetString(3))!), user);

    internal static int AddHeld(StoreSession db, string key, string user, string name, string json, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO held_sale VALUES(@p0,@p1,@p2,@p3,@p4)", key, user, name, timestamp.ToString("O"), json);

    internal static int UpdateHeld(StoreSession db, string name, string json, string key, string user, DateTimeOffset timestamp) =>
        db.Connection.Run("UPDATE held_sale SET label=@p0,updated=@p1,items=@p2 WHERE id=@p3 AND employee=@p4",
            name, timestamp.ToString("O"), json, key, user);

    internal static int DiscardHeld(StoreSession db, string id, string user) =>
        db.Connection.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1", id, user);

    internal static List<InvoiceHeader> RecentInvoices(StoreSession db) =>
        db.Connection.Query(InvoiceQuery + " ORDER BY i.number DESC LIMIT 100", ReadInvoice);

    internal static List<InvoiceHeader> InvoiceByNumber(StoreSession db, long? number) =>
        db.Connection.Query(InvoiceQuery + " WHERE i.number=@p0", ReadInvoice, number);

    internal static List<InvoiceHeader> InvoiceForSale(StoreSession db, string receipt) =>
        db.Connection.Query(InvoiceQuery + " WHERE i.receipt=@p0", ReadInvoice, receipt);

    internal static int InsertInvoice(StoreSession db, Receipt sale, string user, DateTimeOffset now, string buyer, string? due, string note) =>
        db.Connection.Run("""
            INSERT INTO invoice(receipt,employee,issued,seller,address,phone,buyer,due,note)
            SELECT @p0,@p1,@p2,s.name,COALESCE(t.address,''),COALESCE(t.phone,''),@p3,@p4,@p5
            FROM store s LEFT JOIN receipt_settings t ON t.singleton=s.singleton
            """, sale.Id, user, now.ToString("O"), buyer, due, note);

    internal static List<(string Product, int Months)> WarrantyRules(StoreSession db, string receipt) =>
        db.Connection.Query("""
            SELECT l.product,w.months FROM line l JOIN warranty_rule w ON w.product=l.product
            WHERE l.receipt=@p0 AND EXISTS(SELECT 1 FROM business_settings WHERE warranty_tracking=1)
            """, r => (Product: r.GetString(0), Months: r.GetInt32(1)), receipt);

    internal static int AddWarranty(StoreSession db, string receipt, string product, string expiry) =>
        db.Connection.Run("INSERT INTO warranty VALUES(@p0,@p1,@p2)", receipt, product, expiry);

    internal static long ProductCount(StoreSession db, WarrantyInput input) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE id=@p0", input.Product);

    internal static string? SaleDay(StoreSession db, WarrantyInput input) =>
        db.Connection.Value<string>("SELECT day FROM receipt WHERE id=@p0", input.Receipt);

    internal static int DeleteRule(StoreSession db, WarrantyInput input) =>
        db.Connection.Run("DELETE FROM warranty_rule WHERE product=@p0", input.Product);

    internal static int SetRule(StoreSession db, WarrantyInput input) =>
        db.Connection.Run("""
            INSERT INTO warranty_rule VALUES(@p0,@p1)
            ON CONFLICT(product) DO UPDATE SET months=excluded.months
            """, input.Product, input.Months);

    internal static List<WarrantyRow> Warranties(StoreSession db, DateTimeOffset now) =>
        db.Connection.Query("""
            WITH coverage AS (
              SELECT r.id,r.number,r.day,l.name,l.barcode,COALESCE(i.buyer,c.name) buyer,s.code,
                CASE WHEN s.code IS NOT NULL THEN EXISTS(
                  SELECT 1 FROM serial_unit u WHERE u.sale=r.id AND u.product=l.product AND u.code=s.code)
                ELSE l.quantity-COALESCE((SELECT SUM(b.quantity) FROM receipt f JOIN line b ON b.receipt=f.id
                  WHERE f.original=r.id AND b.product=l.product),0) END remaining,p.weighted,w.expires
              FROM warranty w JOIN receipt r ON r.id=w.receipt
              JOIN line l ON l.receipt=w.receipt AND l.product=w.product
              JOIN product p ON p.id=l.product
              LEFT JOIN line_serial s ON s.receipt=w.receipt AND s.product=w.product
              LEFT JOIN customer c ON c.id=r.customer LEFT JOIN invoice i ON i.receipt=r.id
            )
            SELECT *,CASE WHEN remaining=0 THEN 'Returned' WHEN expires<@p0 THEN 'Expired'
                WHEN expires<=@p1 THEN 'Expiring soon' ELSE 'Active' END
            FROM coverage ORDER BY number DESC,name,code
            """, r => new WarrantyRow(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt32(7), r.GetBoolean(8),
                r.GetString(9), r.GetString(10)), Day(now), Day(now.AddDays(30)));
}
