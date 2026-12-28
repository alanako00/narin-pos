namespace Market.Core.Infrastructure;

internal static class StockData
{
    internal static int InsertMovement(StoreSession db, string product, string user, string? receipt, long delta, string reason, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO movement VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                Key(), product, user, receipt, timestamp.ToString("O"), delta, reason);

    internal static List<Movement> Movements(StoreSession db, string? product, int offset) =>
        db.Connection.Query($"""
            SELECT m.occurred,p.name,e.name,m.delta,p.weighted,m.reason,r.number
            FROM movement m JOIN product p ON p.id=m.product JOIN employee e ON e.id=m.employee
            LEFT JOIN receipt r ON r.id=m.receipt {(product == null ? "" : "WHERE m.product=@p1")}
            ORDER BY m.occurred DESC,m.rowid DESC LIMIT 100 OFFSET @p0
            """, r => new Movement(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4),
                r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6)), product == null ? [offset] : [offset, product]);

    internal static int BeginCount(StoreSession db, string id, string user, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO stocktake VALUES(@p0,@p1,@p2)", id, user, timestamp.ToString("O"));

    internal static List<(int Stock, int Revision, string Barcode, string Name, bool Weighted, long Cost)> CountSnapshot(StoreSession db, StockCount count) =>
        db.Connection.Query("SELECT stock,revision,barcode,name,weighted,cost FROM product WHERE id=@p0 AND track_stock=1",
                r => (Stock: r.GetInt32(0), Revision: r.GetInt32(1), Barcode: r.GetString(2), Name: r.GetString(3), Weighted: r.GetBoolean(4), Cost: r.GetInt64(5)), count.Product);

    internal static long Serialized(StoreSession db, string id) =>
        db.Connection.Value<long>("SELECT serialized FROM product WHERE id=@p0", id);

    internal static int SetCount(StoreSession db, StockCount count) =>
        db.Connection.Run("UPDATE product SET stock=@p0,revision=revision+1 WHERE id=@p1", count.Quantity, count.Product);

    internal static int AddCountLine(StoreSession db, string id, StockCount count, (int Stock, int Revision, string Barcode, string Name, bool Weighted, long Cost) p, long value) =>
        db.Connection.Run("INSERT INTO stocktake_line VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                id, count.Product, p.Barcode, p.Name, p.Stock, count.Quantity, p.Weighted, p.Cost, value);

    internal static List<StocktakeSummary> Stocktakes(StoreSession db) =>
        db.Connection.Query("""
            SELECT s.id,e.name,s.occurred,(SELECT count(*) FROM stocktake_line WHERE stocktake=s.id)
            FROM stocktake s JOIN employee e ON e.id=s.employee ORDER BY s.occurred DESC
            """, r => new StocktakeSummary(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));

    internal static List<StocktakeLine> Counts(StoreSession db, string id) =>
        db.Connection.Query("SELECT barcode,name,previous,actual,weighted,cost,value FROM stocktake_line WHERE stocktake=@p0 ORDER BY name",
            r => new StocktakeLine(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4), r.GetInt64(5), r.GetInt64(6)), id);

    internal static List<SerialUnit> SerialUnits(StoreSession db, string product) =>
        db.Connection.Query("""
            SELECT u.code,r.number FROM serial_unit u LEFT JOIN receipt r ON u.sale=r.id
            WHERE u.product=@p0 ORDER BY u.sale IS NOT NULL,u.code
            """, r => new SerialUnit(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1)), product);

    internal static int AddSerial(StoreSession db, string product, string code) =>
        db.Connection.Run("INSERT INTO serial_unit(product,code) VALUES(@p0,@p1) ON CONFLICT DO NOTHING", product, code);

    internal static long TrackingEnabled(StoreSession db) =>
        db.Connection.Value<long>("SELECT serial_tracking FROM business_settings");

    internal static List<(int Stock, bool Active, string Name)> SerialProduct(StoreSession db, string id, SerialChange change) =>
        db.Connection.Query("""
            SELECT stock,serialized,name FROM product
            WHERE id=@p0 AND revision=@p1 AND track_stock=1 AND weighted=0
            """, r => (Stock: r.GetInt32(0), Active: r.GetBoolean(1), Name: r.GetString(2)), id, change.Revision);

    internal static int RemoveAvailable(StoreSession db, string id) =>
        db.Connection.Run("DELETE FROM serial_unit WHERE product=@p0 AND sale IS NULL", id);

    internal static int RemoveSerial(StoreSession db, string id, string code) =>
        db.Connection.Run("DELETE FROM serial_unit WHERE product=@p0 AND code=@p1 AND sale IS NULL", id, code);

    internal static int ChangeTracking(StoreSession db, SerialChange change, int delta, string id) =>
        db.Connection.Run("UPDATE product SET serialized=@p0,stock=stock+@p1,revision=revision+1 WHERE id=@p2",
            change.Action != "disable", delta, id);

    internal static int SellSerial(StoreSession db, string receipt, Item item, string code) =>
        db.Connection.Run("UPDATE serial_unit SET sale=@p0 WHERE product=@p1 AND code=@p2 AND sale IS NULL",
                    receipt, item.Id, code);

    internal static int ReturnSerial(StoreSession db, Item item, string code, Receipt original, bool active) =>
        db.Connection.Run(active ? "UPDATE serial_unit SET sale=NULL WHERE product=@p0 AND code=@p1 AND sale=@p2"
                    : "DELETE FROM serial_unit WHERE product=@p0 AND code=@p1 AND sale=@p2", item.Id, code, original.Id);

    internal static int SerialHistory(StoreSession db, string receipt, Item item, string code) =>
        db.Connection.Run("INSERT INTO line_serial VALUES(@p0,@p1,@p2)", receipt, item.Id, code);

    internal static List<(long Stock, long Cost, string? Expiry, bool Weighted)> ProductStock(StoreSession db, OrderLine item) =>
        db.Connection.Query("SELECT stock,cost,expiry,weighted FROM product WHERE id=@p0",
                r => (Stock: r.GetInt64(0), Cost: r.GetInt64(1), Expiry: r.IsDBNull(2) ? null : r.GetString(2), Weighted: r.GetBoolean(3)), item.Product);

    internal static int ReceiveStock(StoreSession db, OrderLine item, long cost, string id) =>
        db.Connection.Run("""
                UPDATE product SET stock=stock+@p0,cost=@p1,expiry=@p2,revision=revision+1,
                supplier=(SELECT supplier FROM purchase WHERE id=@p3) WHERE id=@p4
                """, item.Quantity, cost, item.Expiry, id, item.Product);

    internal static int AdjustStock(StoreSession db, int delta, SaleLine x) =>
        db.Connection.Run("""
                UPDATE product SET stock=stock+@p0,revision=revision+1
                WHERE id=@p1 AND stock+@p0 BETWEEN 0 AND @p2
                """, delta, x.Id, StoreLimits.Stock);
}
