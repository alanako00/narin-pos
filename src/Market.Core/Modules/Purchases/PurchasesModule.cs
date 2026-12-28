namespace Market.Core.Modules.Purchases;

internal sealed class PurchasesModule(IStoreTransactions store, IStockPosting stock, ISupplierPosting suppliers) : IPurchases
{
    public long OrderStock(string user, Order order) => store.Write(db =>
    {
        Demand(db, user, "purchasing");
        if (order.Id == Guid.Empty || order.Items is not { Length: > 0 and <= StoreLimits.TransactionLines } ||
           order.Items.Any(i => i == null || i.Quantity is < 1 or > StoreLimits.Stock || i.Cost is < 0 or > StoreLimits.UnitPrice) ||
           order.Items.DistinctBy(x => x.Product).Count() != order.Items.Length)
            throw new StoreError("Choose distinct products and valid quantities.");
        var id = order.Id.ToString("N");
        if (PurchasesData.SupplierCount(db, order) != 1)
            throw new StoreError("Supplier not found.");
        PurchasesData.AddOrder(db, id, order, user, store.Now);
        var no = PurchasesData.OrderNumber(db, id);
        foreach (var line in order.Items)
        {
            if (PurchasesData.TrackedCount(db, line) != 1)
                throw new StoreError("Choose a stock-tracked product.");
            if (!db.Enabled("serialTracking") && PurchasesData.IsSerialized(db,line.Product))
                throw new StoreError("Enable serial tracking before ordering additional serialized stock.");
            PurchasesData.AddLine(db, id, line with { Expiry = Expiry(line.Expiry) });
        }
        store.Audit(db, user, "Purchase order", "#" + no);
        return no;
    });

    static List<OrderLine> OrderItems(StoreSession db, string id) => PurchasesData.Lines(db, id);

    public List<Purchase> Orders(string user, int offset = 0)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "purchasing", settlement: true);
        var rows = PurchasesData.Orders(db, offset, pendingOnly: !db.Enabled("purchasing"));
        foreach (var p in rows) p.Items.AddRange(OrderItems(db, p.Id));
        return rows;
    }

    public bool FinishOrder(string user, string id, bool receive, Receiving? input = null) => store.Write(db =>
    {
        Demand(db, user, "purchasing", settlement: true);
        var state = receive ? "Received" : "Cancelled";
        if (PurchasesData.CompleteOrder(db, state, user, id, store.Now) != 1) throw new StoreError("This order is no longer pending.");
        var no = PurchasesData.OrderNumber(db, id);
        long purchaseCost = 0;
        if (receive)
        {
            foreach (var item in OrderItems(db, id))
                purchaseCost = checked(purchaseCost + stock.Receive(db, user, id, no, item, input));
            suppliers.AddSupplierEntry(db, user, PurchasesData.OrderSupplier(db, id)!, purchaseCost, "PO #" + no, id);
        }
        store.Audit(db, user, "Purchase " + state, "#" + no);
        return true;
    });
}
