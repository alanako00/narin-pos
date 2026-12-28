namespace Market.Core.Infrastructure;

internal static class PurchasesData
{
    internal static bool IsSerialized(StoreSession db, string product) =>
        db.Connection.Value<long>("SELECT serialized FROM product WHERE id=@p0", product)==1;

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
        db.Connection.Run("INSERT INTO purchase_item VALUES(@p0,@p1,@p2,@p3,@p4)", id, line.Product, line.Quantity, line.Cost, line.Expiry);

    internal static List<OrderLine> Lines(StoreSession db, string id) =>
        db.Connection.Query("""
        SELECT product,quantity,cost,expiry FROM purchase_item WHERE purchase_id=@p0 ORDER BY rowid
        """, r => new OrderLine(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3)), id);

    internal static List<Purchase> Orders(StoreSession db, int offset, bool pendingOnly) =>
        db.Connection.Query("""
            SELECT p.number,p.id,s.name,p.created,p.state FROM purchase p JOIN supplier s ON p.supplier=s.id
            WHERE @p1=0 OR p.state='Pending'
            ORDER BY (p.state='Pending') DESC,p.number DESC LIMIT 100 OFFSET @p0
            """, r => new Purchase(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), []), offset, pendingOnly);

    internal static int CompleteOrder(StoreSession db, string state, string user, string id, DateTimeOffset timestamp) =>
        db.Connection.Run("UPDATE purchase SET state=@p0,completed=@p1,completed_by=@p2 WHERE id=@p3 AND state='Pending'",
                state, timestamp.ToString("O"), user, id);

    internal static string? OrderSupplier(StoreSession db, string id) =>
        db.Connection.Value<string>("SELECT supplier FROM purchase WHERE id=@p0", id);
}
