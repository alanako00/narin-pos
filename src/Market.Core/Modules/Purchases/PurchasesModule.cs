using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Purchases;

internal sealed class PurchasesModule(StoreDatabase store, IStockPosting stock, ISupplierPosting suppliers) : IPurchases
{
    public long OrderStock(string user, Order order) => store.Write(db =>
    {
        Authorize(db, user, true);
        if (order.Id == Guid.Empty || order.Items is not { Length: > 0 and <= StoreLimits.TransactionLines } ||
           order.Items.Any(i => i == null || i.Quantity is < 1 or > StoreLimits.Stock || i.Cost is < 0 or > StoreLimits.UnitPrice) ||
           order.Items.DistinctBy(x => x.Product).Count() != order.Items.Length)
            throw new StoreError("Choose distinct products and valid quantities.");
        var id = order.Id.ToString("N");
        if (db.Value<long>("SELECT count(*) FROM supplier WHERE id=@p0", order.Supplier) != 1)
            throw new StoreError("Supplier not found.");
        db.Run("INSERT INTO purchase(id,supplier,employee,created,state) VALUES(@p0,@p1,@p2,@p3,'Pending')",
            id, order.Supplier, user, store.Now.ToString("O"));
        var no = db.Value<long>("SELECT number FROM purchase WHERE id=@p0", id);
        foreach (var line in order.Items)
        {
            if (db.Value<long>("SELECT count(*) FROM product WHERE id=@p0 AND track_stock=1", line.Product) != 1)
                throw new StoreError("Choose a stock-tracked product.");
            db.Run("INSERT INTO purchase_item VALUES(@p0,@p1,@p2,@p3,@p4)", id, line.Product, line.Quantity, line.Cost, Expiry(line.Expiry));
        }
        store.Audit(db, user, "Purchase order", "#" + no);
        return no;
    });

    static List<OrderLine> OrderItems(SqliteConnection db, string id) => db.Query("""
        SELECT product,quantity,cost,expiry FROM purchase_item WHERE purchase_id=@p0 ORDER BY rowid
        """, r => new OrderLine(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3)), id);

    public List<Purchase> Orders(string user, int offset = 0)
    {
        using var db = store.Open();
        Authorize(db, user, true);
        var rows = db.Query("""
            SELECT p.number,p.id,s.name,p.created,p.state FROM purchase p JOIN supplier s ON p.supplier=s.id
            ORDER BY (p.state='Pending') DESC,p.number DESC LIMIT 100 OFFSET @p0
            """, r => new Purchase(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), []), offset);
        foreach (var p in rows) p.Items.AddRange(OrderItems(db, p.Id));
        return rows;
    }

    public bool FinishOrder(string user, string id, bool receive, Receiving? input=null) => store.Write(db =>
    {
        Authorize(db, user, true);
        var state = receive ? "Received" : "Cancelled";
        if (db.Run("UPDATE purchase SET state=@p0,completed=@p1,completed_by=@p2 WHERE id=@p3 AND state='Pending'",
                state, store.Now.ToString("O"), user, id) != 1) throw new StoreError("This order is no longer pending.");
        var no = db.Value<long>("SELECT number FROM purchase WHERE id=@p0", id);
        long purchaseCost=0;
        if (receive) foreach (var item in OrderItems(db, id))
        {
            var p = db.Query("SELECT stock,cost,expiry,weighted FROM product WHERE id=@p0",
                r => (Stock: r.GetInt64(0), Cost: r.GetInt64(1), Expiry: r.IsDBNull(2) ? null : r.GetString(2), Weighted:r.GetBoolean(3)), item.Product).Single();
            if (p.Stock + item.Quantity > StoreLimits.Stock) throw new StoreError("Stock limit exceeded.");
            if (p.Stock > 0 && p.Expiry != item.Expiry)
                throw new StoreError("Use a separate product for a different expiry date.");
            if (item.Expiry != null && string.CompareOrdinal(item.Expiry, Day(store.Now)) < 0)
                throw new StoreError("Cannot receive expired stock.");
            stock.ReceiveSerials(db, item, input);
            var cost = Round(p.Stock * p.Cost + item.Quantity * item.Cost, p.Stock + item.Quantity);
            db.Run("""
                UPDATE product SET stock=stock+@p0,cost=@p1,expiry=@p2,revision=revision+1,
                supplier=(SELECT supplier FROM purchase WHERE id=@p3) WHERE id=@p4
                """, item.Quantity, cost, item.Expiry, id, item.Product);
            stock.Move(db, user, item.Product, item.Quantity, "PO #" + no);
            purchaseCost=checked(purchaseCost+Round(item.Quantity*item.Cost,p.Weighted?1000:1));
        }
        if(receive)suppliers.AddSupplierEntry(db,user,db.Value<string>("SELECT supplier FROM purchase WHERE id=@p0",id)!,purchaseCost,"PO #"+no,id);
        store.Audit(db, user, "Purchase " + state, "#" + no);
        return true;
    });
}
