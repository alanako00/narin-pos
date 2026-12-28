using System.Text.Json;
using System.Globalization;

namespace Market.Core.Modules.Sales;

internal sealed class SalesModule(IStoreTransactions store, IFeaturePolicy features) : ISales, ISalePosting
{
    public List<Receipt> History(string user, long? number = null)
    {
        using var db = store.Open();
        Authorize(db, user);
        return number == null ? SalesData.Recent(db)
            : SalesData.ByNumber(db, number);
    }

    public Receipt Details(string user, string id)
    {
        using var db = store.Open();
        Authorize(db, user);
        return Details(db, id);
    }

    public Receipt Details(StoreSession db, string id)
    {
        var receipt = SalesData.ById(db, id).SingleOrDefault()
            ?? throw new StoreError("Receipt not found.");
        var items = SalesData.ReceiptItems(db, id);
        var serials = SalesData.ReceiptSerials(db, id)
            .ToLookup(x => x.Product);
        for (int i = 0; i < items.Count; i++)
        {
            var row = items[i];
            if (serials.Contains(row.Id)) items[i] = row with
            {
                Serials = serials[row.Id].Select(x => x.Code).ToArray(),
                ReturnableSerials = serials[row.Id].Where(x => x.Available).Select(x => x.Code).ToArray()
            };
        }
        return receipt with { Items = items };
    }

    static SaleLine PriceLine(StoreSession db, Item item, string today)
    {
        var x = SalesData.ProductForSale(db, item).SingleOrDefault();
        if (x.Name == null) throw new StoreError("Product not found.");
        if (x.Price != item.Price) throw new StoreError("Price changed. Refresh and review the sale.");
        if (x.Expiry != null && string.CompareOrdinal(x.Expiry, today) < 0) throw new StoreError("Cannot sell expired stock.");
        if (!x.Weighted && item.Quantity > StoreLimits.PiecesPerSaleLine) throw new StoreError("Maximum 100,000 units per line.");
        var gross = MoneyMath.LineValue(item.Quantity, x.Price, x.Weighted);
        if (gross == 0) throw new StoreError("Increase quantity to at least 1 IQD.");
        return new(item.Id, x.Name, x.Barcode, item.Quantity, x.Price, x.Cost, gross, MoneyMath.LineValue(item.Quantity, x.Cost, x.Weighted), x.TrackStock, x.UnitLabel);
    }

    // Cumulative allocation makes repeated partial returns add up to the original sale.
    static SaleLine ReturnLine(StoreSession db, Item item, Receipt original)
    {
        var sold = original.Items!.SingleOrDefault(x => x.Id == item.Id);
        if (sold == null || item.Quantity > sold.Quantity - sold.Returned || item.Price != sold.Price)
            throw new StoreError("Refund exceeds the remaining quantity on the receipt.");
        var prior = SalesData.OriginalCost(db, item, original).Single();
        var q = sold.Returned + item.Quantity;
        // Reserve the last dinar until all of a very small weighted line is returned.
        var net = (long)((decimal)sold.Net * q / sold.Quantity) - sold.Refunded;
        var basis = MoneyMath.Prorate(prior.Basis, q, sold.Quantity) - MoneyMath.Prorate(prior.Basis, sold.Returned, sold.Quantity);
        return new(item.Id, sold.Name, sold.Barcode, item.Quantity, sold.Price, prior.Cost, net, basis,
            SalesData.TracksStock(db, item) == 1, sold.UnitLabel);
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
        using var db = store.Open(snapshot: true);
        Demand(db, user, "promotions");
        return SalesData.Promotions(db);
    }
    public void SavePromotion(string user, Promotion promotion) => store.Write(db =>
    {
        Demand(db, user, "promotions");
        if (promotion.Percent is < 1 or > 99 ||
            !DateOnly.TryParseExact(promotion.Starts, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var start) ||
            !DateOnly.TryParseExact(promotion.Ends, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var end) || end < start)
            throw new StoreError("Check promotion percentage and dates.");
        SalesData.SavePromotion(db, promotion);
        store.Audit(db, user, "Promotion", promotion.Product); return true;
    });
    public void RemovePromotion(string user, string product) => store.Write(db =>
    {
        Demand(db, user, "promotions"); SalesData.RemovePromotion(db, product); return true;
    });
    static SaleQuote ApplyDiscounts(StoreSession db, List<SaleLine> lines, long discount, int percent, bool offers, string day)
    {
        var gross = lines.Sum(x => x.Net);
        if (gross > StoreLimits.SaleTotal) throw new StoreError("Sale total exceeds the limit.");
        if (percent is < 0 or > 99 || discount is < 0 or > StoreLimits.SaleTotal) throw new StoreError("Check discount percentage.");
        if (offers) for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i]; var rate = SalesData.Offer(db, line, day);
            var reduction = Math.Min(line.Net - 1, MoneyMath.Prorate(line.Net, rate, 100));
            lines[i] = line with { Net = line.Net - reduction };
        }
        var afterOffers = lines.Sum(x => x.Net);
        var manual = checked(discount + MoneyMath.Prorate(afterOffers, percent, 100));
        Discount(lines, manual);
        return new SaleQuote(gross, gross - afterOffers, manual, lines.Sum(x => x.Net));
    }
    public SaleQuote Quote(string user, Item[] items, long discount, int percent, bool offers)
    {
        using var db = store.Open(snapshot: true);
        var staff = Demand(db, user, "checkout");
        RequireItems(items);
        var day = Day(store.Now);
        var quote = Price(db, items, null, discount, percent, offers, day).Quote;
        TradeRules.CheckDiscount(db,staff,quote);
        return quote;
    }

    public List<HeldSale> HeldSales(string user)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "heldSales", settlement: true);
        return SalesData.HeldSales(db, user);
    }

    public string HoldSale(string user, string? id, string label, Item[] items) => store.Write(db =>
    {
        Demand(db, user, "heldSales");
        if (items.Length == 0 || items.Length > StoreLimits.TransactionLines || items.DistinctBy(x => x.Id).Count() != items.Length ||
            items.Any(x => x.Quantity < 1 || x.Quantity > StoreLimits.Stock))
            throw new StoreError("Check product quantities and duplicates.");
        var name = Required(label, 80);
        var json = JsonSerializer.Serialize(items);
        var key = id ?? Key();
        if (id == null)
            SalesData.AddHeld(db, key, user, name, json, store.Now);
        else if (SalesData.UpdateHeld(db, name, json, key, user, store.Now) != 1) throw new StoreError("Held sale not found.");
        store.Audit(db, user, "Hold sale", name);
        return key;
    });

    public void DiscardHeldSale(string user, string id) => store.Write(db =>
    {
        Demand(db, user, "heldSales", settlement: true);
        if (SalesData.DiscardHeld(db, id, user) != 1)
            throw new StoreError("Held sale not found.");
        store.Audit(db, user, "Discard held sale", id);
        return true;
    });

    public List<InvoiceHeader> Invoices(string user, long? number = null)
    {
        using var db = store.Open();
        Demand(db, user, "invoices");
        return number == null ? SalesData.RecentInvoices(db)
            : SalesData.InvoiceByNumber(db, number);
    }

    Invoice? FindInvoice(StoreSession db, string receipt)
    {
        var header = SalesData.InvoiceForSale(db, receipt).SingleOrDefault();
        return header == null ? null : new(header, Details(db, receipt));
    }

    public Invoice? GetInvoice(string user, string receipt)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "invoices");
        return FindInvoice(db, receipt);
    }

    public Invoice IssueInvoice(string user, InvoiceRequest input) => store.Write(db =>
    {
        Demand(db, user, "invoices");
        var sale = Details(db, input.Receipt);
        var buyer = sale.CustomerName ?? Required(input.Buyer);
        var note = string.IsNullOrWhiteSpace(input.Note) ? "" : Required(input.Note, 240);
        var due = Expiry(input.Due);
        if (FindInvoice(db, input.Receipt) is { } existing)
        {
            if (existing.Header.Buyer != buyer || existing.Header.Note != note || existing.Header.Due != due)
                throw new StoreError("An invoice already exists for this receipt.");
            return existing;
        }
        if (sale.Original != null || sale.Refunded != 0) throw new StoreError("Choose a sale without refunds.");
        var now = store.Now;
        if (due != null && string.CompareOrdinal(due, Day(now)) < 0) throw new StoreError("Due date cannot be before issue date.");
        SalesData.InsertInvoice(db, sale, user, now, buyer, due, note);
        var invoice = FindInvoice(db, sale.Id)!;
        store.Audit(db, user, "Invoice", $"#{invoice.Header.Number} · receipt #{sale.Number}");
        return invoice;
    });

    static string WarrantyEnd(string day, int months) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture)
        .AddMonths(months).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void IssueWarranties(StoreSession db, string receipt, string day)
    {
        if (!db.Enabled("warrantyTracking")) return;
        var rules = SalesData.WarrantyRules(db, receipt, db.Plan.Rules.DefaultWarrantyMonths);
        foreach (var rule in rules)
            SalesData.AddWarranty(db, receipt, rule.Product, WarrantyEnd(day, rule.Months));
    }

    // Changing a product's future coverage never changes an issued warranty.
    public void SaveWarranty(string user, WarrantyInput input) => store.Write(db =>
    {
        features.Require(db, user, Feature.Warranties);
        if (input.Months is < 0 or > 120 || (input.Receipt != null && input.Months == 0))
            throw new StoreError("Enter 1 to 120 months.");
        if (SalesData.ProductCount(db, input) != 1)
            throw new StoreError("Product not found.");
        if (input.Receipt != null)
        {
            var sale = Details(db, input.Receipt);
            if (sale.Original != null || !sale.Items!.Any(x => x.Id == input.Product && x.Quantity > x.Returned && x.WarrantyUntil == null))
                throw new StoreError("Choose an unreturned sale item without a warranty.");
            var day = SalesData.SaleDay(db, input)!;
            SalesData.AddWarranty(db, input.Receipt, input.Product, WarrantyEnd(day, input.Months));
        }
        else if (input.Months == 0) SalesData.DeleteRule(db, input);
        else SalesData.SetRule(db, input);
        store.Audit(db, user, "Warranty tracking", $"{input.Product} · {input.Receipt ?? "Future sales"} · {input.Months}");
        return true;
    });

    public List<WarrantyRow> Warranties(string user)
    {
        using var db = store.Open();
        features.Require(db, user, Feature.Warranties);
        var now = store.Now;
        return SalesData.Warranties(db, now);
    }
    public (List<SaleLine> Lines, SaleQuote Quote) Price(StoreSession db, Item[] items, Receipt? original,
        long discount, int percent, bool offers, string day)
    {
        if (offers && original == null) RequireFeature(db,"promotions");
        var lines = items.Select(item => original == null
            ? PriceLine(db, item, day) : ReturnLine(db, item, original)).ToList();
        if (original == null) return (lines, ApplyDiscounts(db, lines, discount, percent, offers, day));
        var total = lines.Sum(x => x.Net);
        if (total > StoreLimits.SaleTotal) throw new StoreError("Sale total exceeds the limit.");
        return (lines, new SaleQuote(total, 0, 0, total));
    }
}
