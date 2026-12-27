using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Globalization;

namespace Market.Core.Modules.Sales;

internal sealed class SalesModule(StoreDatabase store, IFeaturePolicy features) : ISales, ISalePosting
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
        r.IsDBNull(11)?null:r.GetString(11),r.GetInt64(12),r.IsDBNull(13)?null:r.GetString(13));

    public List<Receipt> History(string user, long? number = null)
    {
        using var db = store.Open();
        Authorize(db, user);
        return number == null ? db.Query(Headers + " ORDER BY r.number DESC LIMIT 100", Header)
            : db.Query(Headers + " WHERE r.number=@p0", Header, number);
    }

    public Receipt Details(string user, string id)
    {
        using var db = store.Open();
        Authorize(db, user);
        return Details(db, id);
    }

    public Receipt Details(SqliteConnection db, string id)
    {
        var receipt = db.Query(Headers + " WHERE r.id=@p0", Header, id).SingleOrDefault()
            ?? throw new StoreError("Receipt not found.");
        var items = db.Query("""
            SELECT a.product,a.name,a.barcode,a.quantity,a.price,COALESCE(SUM(b.quantity),0),
              a.net,p.weighted,COALESCE(SUM(b.net),0),a.unit_label,w.expires
            FROM line a JOIN product p ON p.id=a.product
            LEFT JOIN warranty w ON w.receipt=a.receipt AND w.product=a.product
            LEFT JOIN receipt f ON f.original=a.receipt
            LEFT JOIN line b ON b.receipt=f.id AND b.product=a.product
            WHERE a.receipt=@p0 GROUP BY a.rowid ORDER BY a.rowid
            """, r => new SoldItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3),
                    r.GetInt64(4), r.GetInt32(5), r.GetInt64(6), r.GetBoolean(7), r.GetInt64(8),r.GetString(9),
                    WarrantyUntil:r.IsDBNull(10)?null:r.GetString(10)), id);
        var serials = db.Query("""
            SELECT l.product,l.code,u.sale=l.receipt FROM line_serial l
            LEFT JOIN serial_unit u ON u.product=l.product AND u.code=l.code
            WHERE l.receipt=@p0 ORDER BY l.rowid
            """, r => (Product:r.GetString(0), Code:r.GetString(1), Available:!r.IsDBNull(2) && r.GetBoolean(2)), id)
            .ToLookup(x => x.Product);
        for (int i=0; i<items.Count; i++)
        {
            var row = items[i];
            if(serials.Contains(row.Id)) items[i] = row with {
                Serials=serials[row.Id].Select(x=>x.Code).ToArray(),
                ReturnableSerials=serials[row.Id].Where(x=>x.Available).Select(x=>x.Code).ToArray()
            };
        }
        return receipt with { Items = items };
    }

    static SaleLine PriceLine(SqliteConnection db, Item item, string today)
    {
        var x = db.Query("""
            SELECT name,barcode,price,cost,weighted,expiry,track_stock,unit_label,v.choice
            FROM product p LEFT JOIN variant v ON v.product=p.id AND EXISTS(
                SELECT 1 FROM business_settings WHERE product_variants=1)
            WHERE p.id=@p0
            """,
            r => (Name: Product.VariantName(r.GetString(0),r.IsDBNull(8)?null:r.GetString(8)), Barcode: r.GetString(1), Price: r.GetInt64(2), Cost: r.GetInt64(3),
            Weighted: r.GetBoolean(4), Expiry: r.IsDBNull(5) ? null : r.GetString(5),TrackStock:r.GetBoolean(6),UnitLabel:r.GetString(7)), item.Id).SingleOrDefault();
        if (x.Name == null) throw new StoreError("Product not found.");
        if (x.Price != item.Price) throw new StoreError("Price changed. Refresh and review the sale.");
        if (x.Expiry != null && string.CompareOrdinal(x.Expiry, today) < 0) throw new StoreError("Cannot sell expired stock.");
        if (!x.Weighted && item.Quantity > StoreLimits.PiecesPerSaleLine) throw new StoreError("Maximum 100,000 units per line.");
        var scale = x.Weighted ? 1000 : 1;
        var gross = Round(x.Price * item.Quantity, scale);
        if (gross == 0) throw new StoreError("Increase quantity to at least 1 IQD.");
        return new(item.Id, x.Name, x.Barcode, item.Quantity, x.Price, x.Cost, gross, Round(x.Cost * item.Quantity, scale),x.TrackStock,x.UnitLabel);
    }

    // Cumulative allocation makes repeated partial returns add up to the original sale.
    static SaleLine ReturnLine(SqliteConnection db, Item item, Receipt original)
    {
        var sold = original.Items!.SingleOrDefault(x => x.Id == item.Id);
        if (sold == null || item.Quantity > sold.Quantity - sold.Returned || item.Price != sold.Price)
            throw new StoreError("Refund exceeds the remaining quantity on the receipt.");
        var prior = db.Query("SELECT cost,basis FROM line WHERE product=@p0 AND receipt=@p1",
            r => (Cost: r.GetInt64(0), Basis: r.GetInt64(1)), item.Id, original.Id).Single();
        var q = sold.Returned + item.Quantity;
        // Reserve the last dinar until all of a very small weighted line is returned.
        var net = (long)((decimal)sold.Net * q / sold.Quantity) - sold.Refunded;
        var basis = MoneyMath.Prorate(prior.Basis, q, sold.Quantity) - MoneyMath.Prorate(prior.Basis, sold.Returned, sold.Quantity);
        return new(item.Id, sold.Name, sold.Barcode, item.Quantity, sold.Price, prior.Cost, net, basis,
            db.Value<long>("SELECT track_stock FROM product WHERE id=@p0",item.Id)==1,sold.UnitLabel);
    }

    static void Discount(List<SaleLine> items, long discount)
    {
        if (discount == 0) return;
        var gross = items.Sum(x => x.Net);
        if (discount < 0 || discount >= gross) throw new StoreError("Discount must be smaller than the total.");
        long accrued = 0, allocated = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var line = items[i];
            accrued += line.Net;
            var share = MoneyMath.Prorate(discount, accrued, gross);
            items[i] = line with { Net = line.Net - (share - allocated) };
            if (items[i].Net < 1) throw new StoreError("Discount leaves a line below 1 IQD.");
            allocated = share;
        }
    }

    public List<Promotion> Promotions(string user)
    {
        using var db=store.Open();Authorize(db,user);
        return db.Query("SELECT product,percent,starts,ends FROM promotion",
            r=>new Promotion(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3)));
    }
    public void SavePromotion(string user,Promotion promotion)=>store.Write(db=>{
        Authorize(db,user,true);
        if(promotion.Percent is <1 or >99||
            !DateOnly.TryParseExact(promotion.Starts,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var start)||
            !DateOnly.TryParseExact(promotion.Ends,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var end)||end<start)
            throw new StoreError("Check promotion percentage and dates.");
        db.Run("INSERT INTO promotion VALUES(@p0,@p1,@p2,@p3) ON CONFLICT(product) DO UPDATE SET percent=excluded.percent,starts=excluded.starts,ends=excluded.ends",
            promotion.Product,promotion.Percent,promotion.Starts,promotion.Ends);
        store.Audit(db,user,"Promotion",promotion.Product);return true;
    });
    public void RemovePromotion(string user,string product)=>store.Write(db=>{
        Authorize(db,user,true);db.Run("DELETE FROM promotion WHERE product=@p0",product);return true;
    });
    static SaleQuote ApplyDiscounts(SqliteConnection db,List<SaleLine> lines,long discount,int percent,bool offers,string day)
    {
        var gross=lines.Sum(x=>x.Net);
        if(gross>StoreLimits.SaleTotal)throw new StoreError("Sale total exceeds the limit.");
        if(percent is <0 or >99||discount is <0 or >StoreLimits.SaleTotal)throw new StoreError("Check discount percentage.");
        if(offers)for(int i=0;i<lines.Count;i++)
        {
            var line=lines[i];var rate=db.Value<long>("SELECT percent FROM promotion WHERE product=@p0 AND starts<=@p1 AND ends>=@p1",line.Id,day);
            var reduction=Math.Min(line.Net-1,MoneyMath.Prorate(line.Net,rate,100));
            lines[i]=line with {Net=line.Net-reduction};
        }
        var afterOffers=lines.Sum(x=>x.Net);
        var manual=checked(discount+MoneyMath.Prorate(afterOffers,percent,100));
        Discount(lines,manual);
        return new SaleQuote(gross,gross-afterOffers,manual,lines.Sum(x=>x.Net));
    }
    public SaleQuote Quote(string user,Item[] items,long discount,int percent,bool offers)
    {
        using var db=store.Open();using var tx=db.BeginTransaction(deferred:true);Authorize(db,user);
        if(items==null||items.Length==0||items.Length>StoreLimits.TransactionLines||items.Any(x=>x==null||x.Quantity<1||x.Quantity>StoreLimits.Stock)||
            items.DistinctBy(x=>x.Id).Count()!=items.Length)throw new StoreError("Check product quantities and duplicates.");
        var day=Day(store.Now);
        return Price(db, items, null, discount, percent, offers, day).Quote;
    }

    public List<HeldSale> HeldSales(string user)
    {
        using var db=store.Open();
        Authorize(db,user);
        return db.Query("SELECT id,label,updated,items FROM held_sale WHERE employee=@p0 ORDER BY updated DESC",
            r=>new HeldSale(r.GetString(0),r.GetString(1),r.GetString(2),JsonSerializer.Deserialize<Item[]>(r.GetString(3))!),user);
    }

    public string HoldSale(string user,string? id,string label,Item[] items)=>store.Write(db=>{
        Authorize(db,user);
        if(items.Length==0||items.Length>StoreLimits.TransactionLines||items.DistinctBy(x=>x.Id).Count()!=items.Length||
            items.Any(x=>x.Quantity<1||x.Quantity>StoreLimits.Stock))
            throw new StoreError("Check product quantities and duplicates.");
        var name=Required(label,80);
        var json=JsonSerializer.Serialize(items);
        var key=id??Key();
        if(id==null)
            db.Run("INSERT INTO held_sale VALUES(@p0,@p1,@p2,@p3,@p4)",key,user,name,store.Now.ToString("O"),json);
        else if(db.Run("UPDATE held_sale SET label=@p0,updated=@p1,items=@p2 WHERE id=@p3 AND employee=@p4",
            name,store.Now.ToString("O"),json,key,user)!=1)throw new StoreError("Held sale not found.");
        store.Audit(db,user,"Hold sale",name);
        return key;
    });

    public void DiscardHeldSale(string user,string id)=>store.Write(db=>{
        Authorize(db,user);
        if(db.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1",id,user)!=1)
            throw new StoreError("Held sale not found.");
        store.Audit(db,user,"Discard held sale",id);
        return true;
    });

    const string InvoiceQuery = """
        SELECT i.number,i.receipt,r.number,i.issued,i.seller,i.address,i.phone,i.buyer,i.due,i.note,r.total
        FROM invoice i JOIN receipt r ON r.id=i.receipt
        """;

    static InvoiceHeader ReadInvoice(SqliteDataReader r) =>
        new(r.GetInt64(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetString(5),
            r.GetString(6),r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.GetString(9),r.GetInt64(10));

    public List<InvoiceHeader> Invoices(string user,long? number=null)
    {
        using var db=store.Open();
        Authorize(db,user,true);
        return number==null ? db.Query(InvoiceQuery+" ORDER BY i.number DESC LIMIT 100",ReadInvoice)
            : db.Query(InvoiceQuery+" WHERE i.number=@p0",ReadInvoice,number);
    }

    Invoice? FindInvoice(SqliteConnection db,string receipt)
    {
        var header=db.Query(InvoiceQuery+" WHERE i.receipt=@p0",ReadInvoice,receipt).SingleOrDefault();
        return header==null ? null : new(header,Details(db,receipt));
    }

    public Invoice? GetInvoice(string user,string receipt)
    {
        using var db=store.Open();
        using var tx=db.BeginTransaction(deferred:true);
        Authorize(db,user,true);
        return FindInvoice(db,receipt);
    }

    public Invoice IssueInvoice(string user,InvoiceRequest input)=>store.Write(db=>{
        Authorize(db,user,true);
        var sale=Details(db,input.Receipt);
        var buyer=sale.CustomerName??Required(input.Buyer);
        var note=string.IsNullOrWhiteSpace(input.Note)?"":Required(input.Note,240);
        var due=Expiry(input.Due);
        if(FindInvoice(db,input.Receipt) is { } existing)
        {
            if(existing.Header.Buyer!=buyer||existing.Header.Note!=note||existing.Header.Due!=due)
                throw new StoreError("An invoice already exists for this receipt.");
            return existing;
        }
        if(sale.Original!=null||sale.Refunded!=0)throw new StoreError("Choose a sale without refunds.");
        var now=store.Now;
        if(due!=null && string.CompareOrdinal(due,Day(now))<0)throw new StoreError("Due date cannot be before issue date.");
        db.Run("""
            INSERT INTO invoice(receipt,employee,issued,seller,address,phone,buyer,due,note)
            SELECT @p0,@p1,@p2,s.name,COALESCE(t.address,''),COALESCE(t.phone,''),@p3,@p4,@p5
            FROM store s LEFT JOIN receipt_settings t ON t.singleton=s.singleton
            """,sale.Id,user,now.ToString("O"),buyer,due,note);
        var invoice=FindInvoice(db,sale.Id)!;
        store.Audit(db,user,"Invoice",$"#{invoice.Header.Number} · receipt #{sale.Number}");
        return invoice;
    });

    static string WarrantyEnd(string day,int months)=>DateOnly.ParseExact(day,"yyyy-MM-dd",CultureInfo.InvariantCulture)
        .AddMonths(months).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    public void IssueWarranties(SqliteConnection db,string receipt,string day)
    {
        var rules=db.Query("""
            SELECT l.product,w.months FROM line l JOIN warranty_rule w ON w.product=l.product
            WHERE l.receipt=@p0 AND EXISTS(SELECT 1 FROM business_settings WHERE warranty_tracking=1)
            """,r=>(Product:r.GetString(0),Months:r.GetInt32(1)),receipt);
        foreach(var rule in rules)
            db.Run("INSERT INTO warranty VALUES(@p0,@p1,@p2)",receipt,rule.Product,WarrantyEnd(day,rule.Months));
    }

    // Changing a product's future coverage never changes an issued warranty.
    public void SaveWarranty(string user,WarrantyInput input)=>store.Write(db=>{
        features.Require(db,user,Feature.Warranties);
        if(input.Months is <0 or >120 || (input.Receipt!=null && input.Months==0))
            throw new StoreError("Enter 1 to 120 months.");
        if(db.Value<long>("SELECT count(*) FROM product WHERE id=@p0",input.Product)!=1)
            throw new StoreError("Product not found.");
        if(input.Receipt!=null)
        {
            var sale=Details(db,input.Receipt);
            if(sale.Original!=null||!sale.Items!.Any(x=>x.Id==input.Product && x.Quantity>x.Returned && x.WarrantyUntil==null))
                throw new StoreError("Choose an unreturned sale item without a warranty.");
            var day=db.Value<string>("SELECT day FROM receipt WHERE id=@p0",input.Receipt)!;
            db.Run("INSERT INTO warranty VALUES(@p0,@p1,@p2)",input.Receipt,input.Product,WarrantyEnd(day,input.Months));
        }
        else if(input.Months==0)db.Run("DELETE FROM warranty_rule WHERE product=@p0",input.Product);
        else db.Run("""
            INSERT INTO warranty_rule VALUES(@p0,@p1)
            ON CONFLICT(product) DO UPDATE SET months=excluded.months
            """,input.Product,input.Months);
        store.Audit(db,user,"Warranty tracking",$"{input.Product} · {input.Receipt??"Future sales"} · {input.Months}");
        return true;
    });

    public List<WarrantyRow> Warranties(string user)
    {
        using var db=store.Open();
        features.Require(db,user,Feature.Warranties);
        var now=store.Now;
        return db.Query("""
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
            """,r=>new WarrantyRow(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),
                r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6),r.GetInt32(7),r.GetBoolean(8),
                r.GetString(9),r.GetString(10)),Day(now),Day(now.AddDays(30)));
    }
    public (List<SaleLine> Lines, SaleQuote Quote) Price(SqliteConnection db, Item[] items, Receipt? original,
        long discount, int percent, bool offers, string day)
    {
        var lines = items.Select(item => original == null
            ? PriceLine(db, item, day) : ReturnLine(db, item, original)).ToList();
        if (original == null) return (lines, ApplyDiscounts(db, lines, discount, percent, offers, day));
        var total = lines.Sum(x => x.Net);
        if (total > StoreLimits.SaleTotal) throw new StoreError("Sale total exceeds the limit.");
        return (lines, new SaleQuote(total, 0, 0, total));
    }
}
