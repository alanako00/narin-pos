using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop
{
    static string[] Codes(string[]? codes, int count)
    {
        if (codes == null || codes.Length != count)
            throw new StoreError("Enter one serial number per unit.");
        var values = codes.Select(c => Required(c).ToUpperInvariant()).ToArray();
        if (values.Distinct(StringComparer.Ordinal).Count() != count)
            throw new StoreError("Duplicate serial number.");
        return values;
    }

    public List<SerialUnit> Serials(string user, string product)
    {
        using var db = Open();
        Authorize(db, user, true);
        return db.Query("""
            SELECT u.code,r.number FROM serial_unit u LEFT JOIN receipt r ON u.sale=r.id
            WHERE u.product=@p0 ORDER BY u.sale IS NOT NULL,u.code
            """, r => new SerialUnit(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1)), product);
    }

    static void AddUnits(SqliteConnection db, string product, string[] codes)
    {
        foreach (var code in codes)
            if (db.Run("INSERT INTO serial_unit(product,code) VALUES(@p0,@p1) ON CONFLICT DO NOTHING", product, code) != 1)
                throw new StoreError("Serial number already registered for this product.");
    }

    public void ChangeSerials(string user, SerialChange change) => Write(db =>
    {
        Authorize(db, user, true);
        if (db.Value<long>("SELECT serial_tracking FROM business_settings") != 1)
            throw new StoreError("Enable serial number tracking in Business settings.");
        var id = change.Product;
        var p = db.Query("""
            SELECT stock,serialized,name FROM product
            WHERE id=@p0 AND revision=@p1 AND track_stock=1 AND weighted=0
            """, r => (Stock:r.GetInt32(0), Active:r.GetBoolean(1), Name:r.GetString(2)), id, change.Revision).SingleOrDefault();
        if (p.Name == null) throw new StoreError("Select a current, non-weighted stock item.");
        int count = change.Codes?.Length ?? 0;
        int delta = 0;
        switch (change.Action)
        {
            case "enable" when !p.Active:
                AddUnits(db, id, Codes(change.Codes, p.Stock));
                break;
            case "disable" when p.Active && count == 0:
                // Preserve sold units for historical returns and leave the numeric stock unchanged.
                db.Run("DELETE FROM serial_unit WHERE product=@p0 AND sale IS NULL", id);
                break;
            case "add" when p.Active && count > 0:
                if (count > StoreLimits.Stock - p.Stock) throw new StoreError("Stock limit exceeded.");
                AddUnits(db, id, Codes(change.Codes, count));
                delta = count;
                break;
            case "remove" when p.Active && count > 0:
                foreach (var code in Codes(change.Codes, count))
                    if (db.Run("DELETE FROM serial_unit WHERE product=@p0 AND code=@p1 AND sale IS NULL", id, code) != 1)
                        throw new StoreError("Serial number is not in stock.");
                delta = -count;
                break;
            default: throw new StoreError("Check tracking status and serial numbers.");
        }
        db.Run("UPDATE product SET serialized=@p0,stock=stock+@p1,revision=revision+1 WHERE id=@p2",
            change.Action != "disable", delta, id);
        Move(db, user, id, delta, "Serial " + change.Action);
        Audit(db, user, "Serial " + change.Action, $"{p.Name} · {count}");
        return true;
    });

    static void RecordSerials(SqliteConnection db, string receipt, Item item, Receipt? original)
    {
        bool active = db.Value<long>("SELECT serialized FROM product WHERE id=@p0", item.Id) == 1;
        bool soldWithSerials = original?.Items!.Single(x => x.Id == item.Id).Serials != null;
        if (!active && !soldWithSerials)
        {
            if (item.Serials is { Length: > 0 }) throw new StoreError("Tracking is off for this product.");
            return;
        }
        var codes = Codes(item.Serials, item.Quantity);
        // Returns of sales made before enrollment need newly supplied serials.
        if (original != null && !soldWithSerials) AddUnits(db, item.Id, codes);
        foreach (var code in codes)
        {
            if (original == null)
            {
                if (db.Run("UPDATE serial_unit SET sale=@p0 WHERE product=@p1 AND code=@p2 AND sale IS NULL",
                    receipt, item.Id, code) != 1) throw new StoreError("Serial number is not in stock.");
            }
            else if (soldWithSerials)
            {
                var sql = active ? "UPDATE serial_unit SET sale=NULL WHERE product=@p0 AND code=@p1 AND sale=@p2"
                    : "DELETE FROM serial_unit WHERE product=@p0 AND code=@p1 AND sale=@p2";
                if (db.Run(sql, item.Id, code, original.Id) != 1)
                    throw new StoreError("This serial number cannot be returned against that receipt.");
            }
            db.Run("INSERT INTO line_serial VALUES(@p0,@p1,@p2)", receipt, item.Id, code);
        }
    }

    static void CheckSerials(SqliteConnection db)
    {
        if (db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM product p WHERE
              (CASE WHEN p.serialized=1 THEN p.stock ELSE 0 END) <>
              (SELECT count(*) FROM serial_unit u WHERE u.product=p.id AND u.sale IS NULL))
            OR EXISTS(SELECT 1 FROM serial_unit u WHERE u.sale IS NOT NULL AND NOT EXISTS(
              SELECT 1 FROM line_serial l WHERE l.receipt=u.sale AND l.product=u.product AND l.code=u.code))
            OR EXISTS(SELECT 1 FROM line_serial s JOIN line l USING(receipt,product)
              GROUP BY s.receipt,s.product HAVING count(*)<>l.quantity)
            OR EXISTS(SELECT 1 FROM line_serial s JOIN receipt r ON r.id=s.receipt WHERE r.original IS NULL AND
              (SELECT count(*) FROM serial_unit u WHERE u.sale=s.receipt AND u.product=s.product AND u.code=s.code) +
              (SELECT count(*) FROM receipt f JOIN line_serial b ON b.receipt=f.id
                WHERE f.original=s.receipt AND b.product=s.product AND b.code=s.code) <> 1)
            """) != 0) throw new StoreError("Invalid serial balance.");
    }
}
