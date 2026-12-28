namespace Market.Core.Modules.Stock;

internal sealed class StockModule(IStoreTransactions store) : IStock, IStockPosting
{
    public void Move(StoreSession db, string user, string product, long delta, string reason, string? receipt = null)
    {
        if (delta != 0)
            StockData.InsertMovement(db, product, user, receipt, delta, reason, store.Now);
    }

    public List<Movement> Movements(string user, string? product = null, int offset = 0)
    {
        using var db = store.Open();
        Demand(db, user, "inventory");
        return StockData.Movements(db, product, offset);
    }

    public int CompleteStocktake(string user, IReadOnlyList<StockCount> counts) => store.Write(db =>
    {
        Demand(db, user, "stocktaking");
        if (counts.Count == 0 || counts.Count > 20000 || counts.Select(x => x.Product).Distinct().Count() != counts.Count ||
            counts.Any(x => x.Quantity < 0 || x.Quantity > StoreLimits.Stock)) throw new StoreError("Check product quantities and duplicates.");
        var id = Key();
        StockData.BeginCount(db, id, user, store.Now);
        foreach (var count in counts)
        {
            var previous = StockData.CountSnapshot(db, count);
            if (previous.Count != 1 || previous[0].Revision != count.Revision) throw new StoreError("Stock or product details changed. Refresh before editing.");
            var p = previous[0];
            if (count.Quantity != p.Stock && StockData.Serialized(db, count.Product) == 1)
                throw new StoreError("Use Serial numbers to change tracked stock.");
            StockData.SetCount(db, count);
            int delta = count.Quantity - p.Stock;
            long value = MoneyMath.LineValue(delta, p.Cost, p.Weighted);
            StockData.AddCountLine(db, id, count, p, value);
            Move(db, user, count.Product, delta, "Stocktaking");
        }
        store.Audit(db, user, "Stocktaking", $"{counts.Count} counted products");
        return counts.Count;
    });
    public List<StocktakeSummary> Stocktakes(string user)
    {
        using var db = store.Open(); Demand(db, user, "stocktaking");
        return StockData.Stocktakes(db);
    }
    public List<StocktakeLine> StocktakeDetails(string user, string id)
    {
        using var db = store.Open(); Demand(db, user, "stocktaking");
        return StockData.Counts(db, id);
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

    public IReadOnlySet<string> SerializedProducts(string user, IReadOnlyList<string> products)
    {
        using var db = store.Open(snapshot: true);
        Authorize(db, user);
        // Index lookups on just the current receipt keep the checkout independent of catalog size.
        return products.Where(id => StockData.Serialized(db, id) == 1).ToHashSet(StringComparer.Ordinal);
    }

    public List<SerialUnit> Serials(string user, string product)
    {
        using var db = store.Open();
        if (!Permitted(db, Authorize(db,user), "serialTracking") || !db.Plan.Features.Contains("serialTracking"))
            throw new UnauthorizedAccessException();
        // A local switch-off leaves receipt history intact and hides the live register.
        return db.Enabled("serialTracking") ? StockData.SerialUnits(db, product) : [];
    }

    static void AddUnits(StoreSession db, string product, string[] codes)
    {
        foreach (var code in codes)
            if (StockData.AddSerial(db, product, code) != 1)
                throw new StoreError("Serial number already registered for this product.");
    }

    public void ChangeSerials(string user, SerialChange change) => store.Write(db =>
    {
        Demand(db, user, "serialTracking");
        if (StockData.TrackingEnabled(db) != 1)
            throw new StoreError("Enable serial number tracking in Business settings.");
        var id = change.Product;
        var p = StockData.SerialProduct(db, id, change).SingleOrDefault();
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
                StockData.RemoveAvailable(db, id);
                break;
            case "add" when p.Active && count > 0:
                if (count > StoreLimits.Stock - p.Stock) throw new StoreError("Stock limit exceeded.");
                AddUnits(db, id, Codes(change.Codes, count));
                delta = count;
                break;
            case "remove" when p.Active && count > 0:
                foreach (var code in Codes(change.Codes, count))
                    if (StockData.RemoveSerial(db, id, code) != 1)
                        throw new StoreError("Serial number is not in stock.");
                delta = -count;
                break;
            default: throw new StoreError("Check tracking status and serial numbers.");
        }
        StockData.ChangeTracking(db, change, delta, id);
        Move(db, user, id, delta, "Serial " + change.Action);
        store.Audit(db, user, "Serial " + change.Action, $"{p.Name} · {count}");
        return true;
    });

    static void RecordSerials(StoreSession db, string receipt, Item item, Receipt? original)
    {
        bool active = StockData.Serialized(db, item.Id) == 1;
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
                if (StockData.SellSerial(db, receipt, item, code) != 1) throw new StoreError("Serial number is not in stock.");
            }
            else if (soldWithSerials)
            {
                if (StockData.ReturnSerial(db, item, code, original, active) != 1)
                    throw new StoreError("This serial number cannot be returned against that receipt.");
            }
            StockData.SerialHistory(db, receipt, item, code);
        }
    }
    static void ReceiveSerials(StoreSession db, OrderLine item, Receiving? input)
    {
        if (StockData.Serialized(db, item.Product) == 1)
            AddUnits(db, item.Product, Codes(input?.Serials?.GetValueOrDefault(item.Product), item.Quantity));
        else if (input?.Serials?.ContainsKey(item.Product) == true)
            throw new StoreError("Tracking is off for this product.");
    }

    public long Receive(StoreSession db, string user, string id, long no, OrderLine item, Receiving? input)
    {
        var p = StockData.ProductStock(db, item).Single();
        if (p.Stock + item.Quantity > StoreLimits.Stock) throw new StoreError("Stock limit exceeded.");
        if (p.Stock > 0 && p.Expiry != item.Expiry)
            throw new StoreError("Use a separate product for a different expiry date.");
        if (item.Expiry != null && string.CompareOrdinal(item.Expiry, Day(store.Now)) < 0)
            throw new StoreError("Cannot receive expired stock.");
        ReceiveSerials(db, item, input);
        var cost = Round(p.Stock * p.Cost + item.Quantity * item.Cost, p.Stock + item.Quantity);
        StockData.ReceiveStock(db, item, cost, id);
        Move(db, user, item.Product, item.Quantity, "PO #" + no);
        return MoneyMath.LineValue(item.Quantity, item.Cost, p.Weighted);
    }

    public void PostLine(StoreSession db, string user, string receipt, SaleLine line, Item item, Receipt? original)
    {
        int delta = original == null ? -line.Quantity : line.Quantity;
        if (line.TrackStock && StockData.AdjustStock(db, delta, line) != 1)
            throw new StoreError($"Check available stock for {line.Name}.");
        RecordSerials(db, receipt, item, original);
        if (line.TrackStock) Move(db, user, line.Id, delta, original == null ? "Sale" : "Return", receipt);
    }
}
