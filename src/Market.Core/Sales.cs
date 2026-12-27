using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Market.Core;

public sealed partial class Shop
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
        using var db = Open();
        Authorize(db, user);
        return number == null ? db.Query(Headers + " ORDER BY r.number DESC LIMIT 100", Header)
            : db.Query(Headers + " WHERE r.number=@p0", Header, number);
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

    record Entry(string Id, string Name, string Barcode, int Quantity, long Price, long Cost, long Net, long Basis,bool TrackStock,string UnitLabel);

    static long Round(decimal amount, long divisor) => (long)Math.Round(amount / divisor, 0, MidpointRounding.AwayFromZero);

    static Entry PriceLine(SqliteConnection db, Item item, string today)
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
    static Entry ReturnLine(SqliteConnection db, Item item, Receipt original)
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

    static void Discount(List<Entry> items, long discount)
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

    public Receipt Pay(string user, Payment payment) => Write(db =>
    {
        var refund = payment.Original != null;
        Authorize(db, user, refund);
        if (payment.Id == Guid.Empty || payment.Items is not { Length: > 0 and <= StoreLimits.TransactionLines } ||
           payment.Items.Any(i => i == null || i.Quantity is < 1 or > StoreLimits.Stock || string.IsNullOrWhiteSpace(i.Id)) ||
           payment.Items.DistinctBy(x => x.Id).Count() != payment.Items.Length)
            throw new StoreError("Check product quantities and duplicates.");
        var id = payment.Id.ToString("N");
        var request = JsonSerializer.Serialize(new { user, payment });
        var previous = db.Value<string>("SELECT request FROM receipt WHERE id=@p0", id);
        if (previous != null)
        {
            if (previous != request) throw new StoreError("This payment reference has already been used.");
            return Details(db, id);
        }
        if(payment.Held!=null&&(refund||db.Value<long>("SELECT count(*) FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user)!=1))
            throw new StoreError("Held sale not found.");
        var now = Now;
        var original = refund ? Details(db, payment.Original!) : null;
        if (original?.Original != null || (refund && (payment.Discount != 0 || payment.Card != 0||payment.Credit!=0||payment.Percent!=0||payment.Customer!=null)))
            throw new StoreError("Refunds must use the original sale.");
        var lines = payment.Items.Select(x => original == null ? PriceLine(db, x, Day(now)) : ReturnLine(db, x, original)).ToList();
        if (lines.Sum(x => x.Net) > StoreLimits.SaleTotal) throw new StoreError("Sale total exceeds the limit.");
        var quote=refund?new SaleQuote(lines.Sum(x=>x.Net),0,0,lines.Sum(x=>x.Net)):
            ApplyDiscounts(db,lines,payment.Discount,payment.Percent,payment.ApplyOffers,Day(now));
        var total = lines.Sum(x => x.Net);
        if(payment.ExpectedTotal!=null&&payment.ExpectedTotal!=total)throw new StoreError("Prices or offers changed. Review the payment again.");
        if (total <= 0) throw new StoreError("Combine small returns into one refund worth at least 1 IQD.");
        var card = original == null ? payment.Card :
            MoneyMath.Prorate(original.Card, original.Refunded + total, original.Total) - original.CardRefunded;
        string? customer=refund?original!.Customer:payment.Customer;
        if(customer!=null)RequireCustomer(db,customer);
        long credit=payment.Credit;
        if(refund)
        {
            credit=0;
            if(original!.Credit>0&&customer!=null)
            {
                var noncard=original.Total-original.Card;
                var previousNoncard=original.Refunded-original.CardRefunded;
                var allocated=MoneyMath.Prorate(original.Credit,previousNoncard+total-card,noncard)-
                    MoneyMath.Prorate(original.Credit,previousNoncard,noncard);
                credit=Math.Min(allocated,CustomerBalance(db,customer));
            }
        }
        var cash = refund ? total - card-credit : payment.Cash;
        if (card < 0 || card > total || credit<0||credit>total-card||(credit>0&&customer==null)||
            cash < total - card-credit || cash > StoreLimits.Tender - card-credit || (credit>0&&cash!=total-card-credit))
            throw new StoreError("Check cash and card amounts.");
        var shift = EnsureShift(db, user, now);
        db.Run("""
            INSERT INTO receipt(id,branch,employee,original,occurred,day,total,cash,request,shift_id,discount,card,customer,credit)
            SELECT @p0,branch,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12 FROM store
            """, id, user, payment.Original, now.ToString("O"), Day(now), total, cash + card+credit, request, shift, quote.Discount+quote.OfferDiscount, card,customer,credit);
        for (int i=0; i<lines.Count; i++)
        {
            var x = lines[i];
            var delta = refund ? x.Quantity : -x.Quantity;
            if (x.TrackStock&&db.Run("""
                UPDATE product SET stock=stock+@p0,revision=revision+1
                WHERE id=@p1 AND stock+@p0 BETWEEN 0 AND @p2
                """, delta, x.Id, StoreLimits.Stock) != 1) throw new StoreError($"Check available stock for {x.Name}.");
            db.Run("""
                INSERT INTO line(receipt,product,name,barcode,quantity,price,cost,net,basis,unit_label)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                """, id, x.Id, x.Name, x.Barcode, x.Quantity, x.Price, x.Cost, x.Net, x.Basis,x.UnitLabel);
            RecordSerials(db,id,payment.Items[i],original);
            if(x.TrackStock)Move(db, user, x.Id, delta, refund ? "Return" : "Sale", id);
        }
        if(!refund)IssueWarranties(db,id,Day(now));
        var result = Details(db, id);
        if(credit>0)RecordCredit(db,user,customer!,refund?-credit:credit,refund?"Credit return":"Credit sale",id);
        if(payment.Held!=null)db.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user);
        Audit(db, user, refund ? "Refund" : "Sale", $"#{result.Number} · {total} IQD · {payment.Discount} off");
        return result;
    });
}
