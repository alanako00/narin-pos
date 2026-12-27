namespace Market.Core.Infrastructure;

internal static class PurchasesData
{
    internal static long SupplierCount(StoreSession db, Order order) =>
        db.Connection.Value<long>("SELECT count(*) FROM supplier WHERE id=@p0", order.Supplier);

    internal static int AddOrder(StoreSession db, string id, Order order, string user, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO purchase(id,supplier,employee,created,state) VALUES(@p0,@p1,@p2,@p3,'Pending')",
            id, order.Supplier, user, timestamp.ToString("O"));

    internal static long OrderNumber(StoreSession db, string id) =>
        db.Connection.Value<long>("SELECT number FROM purchase WHERE id=@p0", id);

    internal static long TrackedCount(StoreSession db, OrderLine line) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE id=@p0 AND track_stock=1", line.Product);

    internal static int AddLine(StoreSession db, string id, OrderLine line) =>
        db.Connection.Run("INSERT INTO purchase_item VALUES(@p0,@p1,@p2,@p3,@p4)", id, line.Product, line.Quantity, line.Cost, Expiry(line.Expiry));

    internal static List<OrderLine> Lines(StoreSession db, string id) =>
        db.Connection.Query("""
        SELECT product,quantity,cost,expiry FROM purchase_item WHERE purchase_id=@p0 ORDER BY rowid
        """, r => new OrderLine(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3)), id);

    internal static List<Purchase> Orders(StoreSession db, int offset) =>
        db.Connection.Query("""
            SELECT p.number,p.id,s.name,p.created,p.state FROM purchase p JOIN supplier s ON p.supplier=s.id
            ORDER BY (p.state='Pending') DESC,p.number DESC LIMIT 100 OFFSET @p0
            """, r => new Purchase(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), []), offset);

    internal static int CompleteOrder(StoreSession db, string state, string user, string id, DateTimeOffset timestamp) =>
        db.Connection.Run("UPDATE purchase SET state=@p0,completed=@p1,completed_by=@p2 WHERE id=@p3 AND state='Pending'",
                state, timestamp.ToString("O"), user, id);

    internal static List<(long Stock, long Cost, string? Expiry, bool Weighted)> ProductStock(StoreSession db, OrderLine item) =>
        db.Connection.Query("SELECT stock,cost,expiry,weighted FROM product WHERE id=@p0",
                r => (Stock: r.GetInt64(0), Cost: r.GetInt64(1), Expiry: r.IsDBNull(2) ? null : r.GetString(2), Weighted:r.GetBoolean(3)), item.Product);

    internal static int ReceiveStock(StoreSession db, OrderLine item, long cost, string id) =>
        db.Connection.Run("""
                UPDATE product SET stock=stock+@p0,cost=@p1,expiry=@p2,revision=revision+1,
                supplier=(SELECT supplier FROM purchase WHERE id=@p3) WHERE id=@p4
                """, item.Quantity, cost, item.Expiry, id, item.Product);

    internal static string? OrderSupplier(StoreSession db, string id) =>
        db.Connection.Value<string>("SELECT supplier FROM purchase WHERE id=@p0",id);
}
