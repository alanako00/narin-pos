using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Globalization;

namespace Market.Core;

public sealed partial class Shop
{
    const string Headers = """
        SELECT r.number,r.id,e.name,r.occurred,r.total,r.cash,o.number
        FROM receipt r JOIN employee e ON e.id=r.employee
        LEFT JOIN receipt o ON o.id=r.original
        """;

    static Receipt Header(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2),
        r.GetString(3), r.GetInt64(4), r.GetInt64(5), r.IsDBNull(6) ? null : r.GetInt64(6));

    public List<Receipt> History(string user, long? number = null)
    {
        using var db = Open();
        Authorize(db, user);
        return db.Query(Headers + " WHERE (@p0 IS NULL OR r.number=@p0) ORDER BY r.number DESC LIMIT 100",
            Header, number);
    }

    public Receipt Details(string user, string id)
    {
        using var db = Open();
        Authorize(db, user);
        return Details(db, id);
    }

    static Receipt Details(SqliteConnection db, string id)
    {
        var receipt = db.Query(Headers + " WHERE r.id=@p0", Header, id).SingleOrDefault()
            ?? throw new StoreError("Receipt not found.");
        var lines = db.Query("""
            SELECT a.product,a.name,a.barcode,a.quantity,a.price,COALESCE((
                SELECT SUM(b.quantity) FROM receipt f JOIN line b ON f.id=b.receipt
                WHERE f.original=a.receipt AND b.product=a.product
            ),0)
            FROM line a WHERE a.receipt=@p0 ORDER BY a.rowid
            """, r => new SoldItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3),
                r.GetInt64(4), r.GetInt32(5)), id);
        return receipt with { Items = lines };
    }

    record Entry(string Id, string Name, string Barcode, int Quantity, long Price, long Cost);

    public Receipt Pay(string user, Payment payment) => Write(db =>
    {
        var refund = payment.Original != null;
        Authorize(db, user, refund);
        if (payment.Id == Guid.Empty || payment.Items is not { Length: > 0 and <= 200 } ||
            payment.Items.Any(i => i == null || i.Quantity is < 1 or > 10000 || string.IsNullOrEmpty(i.Id)) ||
            payment.Items.DistinctBy(i => i.Id).Count() != payment.Items.Length)
            throw new StoreError("Use 1 to 200 distinct products and 1 to 10,000 units each.");
        var id = payment.Id.ToString("N");
        var request = JsonSerializer.Serialize(new { user, payment });
        var previous = db.Value<string>("SELECT request FROM receipt WHERE id=@p0", id);
        if (previous != null)
        {
            if (previous != request) throw new StoreError("This payment reference has already been used.");
            return Details(db, id);
        }

        var original = refund ? Details(db, payment.Original!) : null;
        if (original?.Original != null) throw new StoreError("Only a sale can be refunded.");
        var entries = new List<Entry>();
        foreach (var item in payment.Items)
        {
            var entry = db.Query("""
                SELECT id,name,barcode,price,cost FROM product WHERE id=@p0
                """, r => new Entry(r.GetString(0), r.GetString(1), r.GetString(2), item.Quantity,
                    r.GetInt64(3), r.GetInt64(4)), item.Id).SingleOrDefault()
                ?? throw new StoreError("Product not found.");
            if (original != null)
            {
                var sold = original.Items!.SingleOrDefault(x => x.Id == item.Id);
                if (sold == null || item.Quantity > sold.Quantity - sold.Returned)
                    throw new StoreError("Refund exceeds the remaining quantity on the receipt.");
                entry = entry with
                {
                    Name = sold.Name,
                    Barcode = sold.Barcode,
                    Price = sold.Price,
                    Cost = db.Value<long>("SELECT cost FROM line WHERE product=@p0 AND receipt=@p1",
                        item.Id, original.Id)
                };
            }
            if (entry.Price != item.Price)
                throw new StoreError("Price changed. Refresh and review the sale.");
            entries.Add(entry);
        }

        var total = entries.Sum(x => x.Quantity * x.Price);
        var cash = refund ? total : payment.Cash;
        if (cash < total || cash > 1_000_000_000_000_000)
            throw new StoreError("Check the cash received. It must cover the total.");
        var now = Now;
        db.Run("""
            INSERT INTO receipt(id,branch,employee,original,occurred,day,total,cash,request)
            SELECT @p0,branch,@p1,@p2,@p3,@p4,@p5,@p6,@p7 FROM store
            """, id, user, payment.Original, now.ToString("O"), Day(now), total, cash, request);
        foreach (var x in entries)
        {
            var delta = refund ? x.Quantity : -x.Quantity;
            if (db.Run("""
                UPDATE product SET stock=stock+@p0,revision=revision+1
                WHERE id=@p1 AND stock+@p0 BETWEEN 0 AND 1000000
                """, delta, x.Id) != 1)
                throw new StoreError($"Check available stock for {x.Name}.");
            db.Run("INSERT INTO line VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                id, x.Id, x.Name, x.Barcode, x.Quantity, x.Price, x.Cost);
            Move(db, user, x.Id, delta, refund ? "Return" : "Sale", id);
        }
        return Details(db, id);
    });

    public List<Summary> Report(string user, string month)
    {
        using var db = Open();
        Authorize(db, user, true);
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _)) throw new StoreError("Choose a month.");
        return db.Query("""
            WITH transactions AS (
                SELECT r.id,r.day,r.original,r.total,SUM(l.quantity*l.cost) cost
                FROM receipt r JOIN line l ON l.receipt=r.id
                WHERE r.day BETWEEN @p0 AND @p1 GROUP BY r.id
            )
            SELECT day, SUM(original IS NULL),
                SUM(CASE WHEN original IS NULL THEN total ELSE 0 END),
                SUM(CASE WHEN original IS NOT NULL THEN total ELSE 0 END),
                SUM(CASE WHEN original IS NULL THEN cost ELSE -cost END)
            FROM transactions GROUP BY day ORDER BY day DESC
            """, r => new Summary(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)),
            month + "-01", month + "-31");
    }
}
