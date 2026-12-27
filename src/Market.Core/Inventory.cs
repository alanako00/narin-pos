using Microsoft.Data.Sqlite;
using System.Globalization;
namespace Market.Core;

public sealed partial class Shop
{
    static string? Expiry(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new StoreError("Invalid expiry date.");
        return value;
    }

    public int RenameGroup(string user, Rename input) => Write(db =>
    {
        Authorize(db, user, true);
        var field = input.Field switch { "brand" => "brand", "category" => "category", _ => throw new StoreError("Unknown field.") };
        var size = field == "brand" ? 60 : 40;
        var count = db.Run($"UPDATE product SET {field}=@p0,revision=revision+1 WHERE {field}=@p1",
            Required(input.After, size), Required(input.Before, size));
        Audit(db, user, "Rename " + field, $"{input.Before} → {input.After} ({count})");
        return count;
    });

    public List<Movement> Movements(string user, string? product = null, int offset = 0)
    {
        using var db = Open();
        Authorize(db, user, true);
        var filter = product == null ? "" : "WHERE m.product=@p1";
        return db.Query($"""
            SELECT m.occurred,p.name,e.name,m.delta,p.weighted,m.reason,r.number
            FROM movement m JOIN product p ON p.id=m.product JOIN employee e ON e.id=m.employee
            LEFT JOIN receipt r ON r.id=m.receipt {filter}
            ORDER BY m.occurred DESC,m.rowid DESC LIMIT 100 OFFSET @p0
            """, r => new Movement(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4),
                r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6)), product == null ? [offset] : [offset, product]);
    }

    public long OrderStock(string user, Order order) => Write(db =>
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
            id, order.Supplier, user, Now.ToString("O"));
        var no = db.Value<long>("SELECT number FROM purchase WHERE id=@p0", id);
        foreach (var line in order.Items)
        {
            if (db.Value<long>("SELECT count(*) FROM product WHERE id=@p0 AND track_stock=1", line.Product) != 1)
                throw new StoreError("Choose a stock-tracked product.");
            db.Run("INSERT INTO purchase_item VALUES(@p0,@p1,@p2,@p3,@p4)", id, line.Product, line.Quantity, line.Cost, Expiry(line.Expiry));
        }
        Audit(db, user, "Purchase order", "#" + no);
        return no;
    });

    static List<OrderLine> OrderItems(SqliteConnection db, string id) => db.Query("""
        SELECT product,quantity,cost,expiry FROM purchase_item WHERE purchase_id=@p0 ORDER BY rowid
        """, r => new OrderLine(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3)), id);

    public List<Purchase> Orders(string user, int offset = 0)
    {
        using var db = Open();
        Authorize(db, user, true);
        var rows = db.Query("""
            SELECT p.number,p.id,s.name,p.created,p.state FROM purchase p JOIN supplier s ON p.supplier=s.id
            ORDER BY (p.state='Pending') DESC,p.number DESC LIMIT 100 OFFSET @p0
            """, r => new Purchase(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), []), offset);
        foreach (var p in rows) p.Items.AddRange(OrderItems(db, p.Id));
        return rows;
    }

    public bool FinishOrder(string user, string id, bool receive, Receiving? input=null) => Write(db =>
    {
        Authorize(db, user, true);
        var state = receive ? "Received" : "Cancelled";
        if (db.Run("UPDATE purchase SET state=@p0,completed=@p1,completed_by=@p2 WHERE id=@p3 AND state='Pending'",
                state, Now.ToString("O"), user, id) != 1) throw new StoreError("This order is no longer pending.");
        var no = db.Value<long>("SELECT number FROM purchase WHERE id=@p0", id);
        long purchaseCost=0;
        if (receive) foreach (var item in OrderItems(db, id))
        {
            var p = db.Query("SELECT stock,cost,expiry,weighted FROM product WHERE id=@p0",
                r => (Stock: r.GetInt64(0), Cost: r.GetInt64(1), Expiry: r.IsDBNull(2) ? null : r.GetString(2), Weighted:r.GetBoolean(3)), item.Product).Single();
            if (p.Stock + item.Quantity > StoreLimits.Stock) throw new StoreError("Stock limit exceeded.");
            if (p.Stock > 0 && p.Expiry != item.Expiry)
                throw new StoreError("Use a separate product for a different expiry date.");
            if (item.Expiry != null && string.CompareOrdinal(item.Expiry, Day(Now)) < 0)
                throw new StoreError("Cannot receive expired stock.");
            if (db.Value<long>("SELECT serialized FROM product WHERE id=@p0",item.Product)==1)
                AddUnits(db,item.Product,Codes(input?.Serials?.GetValueOrDefault(item.Product),item.Quantity));
            else if(input?.Serials?.ContainsKey(item.Product)==true)
                throw new StoreError("Tracking is off for this product.");
            var cost = Round(p.Stock * p.Cost + item.Quantity * item.Cost, p.Stock + item.Quantity);
            db.Run("""
                UPDATE product SET stock=stock+@p0,cost=@p1,expiry=@p2,revision=revision+1,
                supplier=(SELECT supplier FROM purchase WHERE id=@p3) WHERE id=@p4
                """, item.Quantity, cost, item.Expiry, id, item.Product);
            Move(db, user, item.Product, item.Quantity, "PO #" + no);
            purchaseCost=checked(purchaseCost+Round(item.Quantity*item.Cost,p.Weighted?1000:1));
        }
        if(receive)AddSupplierEntry(db,user,db.Value<string>("SELECT supplier FROM purchase WHERE id=@p0",id)!,purchaseCost,"PO #"+no,id);
        Audit(db, user, "Purchase " + state, "#" + no);
        return true;
    });
}
