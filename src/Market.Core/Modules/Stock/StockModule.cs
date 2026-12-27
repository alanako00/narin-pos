using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Stock;

internal sealed class StockModule(StoreDatabase store) : IStock, IStockPosting
{
    public void Move(SqliteConnection db, string user, string product, long delta, string reason, string? receipt = null)
    {
        if (delta != 0)
            db.Run("INSERT INTO movement VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                Key(), product, user, receipt, store.Now.ToString("O"), delta, reason);
    }

    public List<Movement> Movements(string user, string? product = null, int offset = 0)
    {
        using var db = store.Open();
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

    public int CompleteStocktake(string user,IReadOnlyList<StockCount> counts)=>store.Write(db=>{
        Authorize(db,user,true);
        if(counts.Count==0||counts.Count>20000||counts.Select(x=>x.Product).Distinct().Count()!=counts.Count||
            counts.Any(x=>x.Quantity<0||x.Quantity>StoreLimits.Stock))throw new StoreError("Check product quantities and duplicates.");
        var id=Key();
        db.Run("INSERT INTO stocktake VALUES(@p0,@p1,@p2)",id,user,store.Now.ToString("O"));
        foreach(var count in counts)
        {
            var previous=db.Query("SELECT stock,revision,barcode,name,weighted,cost FROM product WHERE id=@p0 AND track_stock=1",
                r=>(Stock:r.GetInt32(0),Revision:r.GetInt32(1),Barcode:r.GetString(2),Name:r.GetString(3),Weighted:r.GetBoolean(4),Cost:r.GetInt64(5)),count.Product);
            if(previous.Count!=1||previous[0].Revision!=count.Revision)throw new StoreError("Stock or product details changed. Refresh before editing.");
            var p=previous[0];
            if(count.Quantity!=p.Stock && db.Value<long>("SELECT serialized FROM product WHERE id=@p0",count.Product)==1)
                throw new StoreError("Use Serial numbers to change tracked stock.");
            db.Run("UPDATE product SET stock=@p0,revision=revision+1 WHERE id=@p1",count.Quantity,count.Product);
            int delta=count.Quantity-p.Stock;
            long value=Round((decimal)delta*p.Cost,p.Weighted?1000:1);
            db.Run("INSERT INTO stocktake_line VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                id,count.Product,p.Barcode,p.Name,p.Stock,count.Quantity,p.Weighted,p.Cost,value);
            Move(db,user,count.Product,delta,"Stocktaking");
        }
        store.Audit(db,user,"Stocktaking",$"{counts.Count} counted products");
        return counts.Count;
    });
    public List<StocktakeSummary> Stocktakes(string user)
    {
        using var db=store.Open();Authorize(db,user,true);
        return db.Query("""
            SELECT s.id,e.name,s.occurred,(SELECT count(*) FROM stocktake_line WHERE stocktake=s.id)
            FROM stocktake s JOIN employee e ON e.id=s.employee ORDER BY s.occurred DESC
            """,r=>new StocktakeSummary(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3)));
    }
    public List<StocktakeLine> StocktakeDetails(string user,string id)
    {
        using var db=store.Open();Authorize(db,user,true);
        return db.Query("SELECT barcode,name,previous,actual,weighted,cost,value FROM stocktake_line WHERE stocktake=@p0 ORDER BY name",
            r=>new StocktakeLine(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetBoolean(4),r.GetInt64(5),r.GetInt64(6)),id);
    }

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
        using var db = store.Open();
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

    public void ChangeSerials(string user, SerialChange change) => store.Write(db =>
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
        store.Audit(db, user, "Serial " + change.Action, $"{p.Name} · {count}");
        return true;
    });

    public void RecordSerials(SqliteConnection db, string receipt, Item item, Receipt? original)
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
    public void ReceiveSerials(SqliteConnection db, OrderLine item, Receiving? input)
    {
        if (db.Value<long>("SELECT serialized FROM product WHERE id=@p0",item.Product)==1)
            AddUnits(db,item.Product,Codes(input?.Serials?.GetValueOrDefault(item.Product),item.Quantity));
        else if(input?.Serials?.ContainsKey(item.Product)==true)
            throw new StoreError("Tracking is off for this product.");
    }
}
