namespace Market.Core.Modules.Purchases;

internal sealed class PurchasesModule(IStoreTransactions store, IStockPosting stock, ISupplierPosting suppliers) : IPurchases
{
    public long OrderStock(string user, Order order) => store.Write(db =>
    {
        Authorize(db, user, true);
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
            PurchasesData.AddLine(db, id, line);
        }
        store.Audit(db, user, "Purchase order", "#" + no);
        return no;
    });

    static List<OrderLine> OrderItems(StoreSession db, string id) => PurchasesData.Lines(db, id);

    public List<Purchase> Orders(string user, int offset = 0)
    {
        using var db = store.Open();
        Authorize(db, user, true);
        var rows = PurchasesData.Orders(db, offset);
        foreach (var p in rows) p.Items.AddRange(OrderItems(db, p.Id));
        return rows;
    }

    public bool FinishOrder(string user, string id, bool receive, Receiving? input=null) => store.Write(db =>
    {
        Authorize(db, user, true);
        var state = receive ? "Received" : "Cancelled";
        if (PurchasesData.CompleteOrder(db, state, user, id, store.Now) != 1) throw new StoreError("This order is no longer pending.");
        var no = PurchasesData.OrderNumber(db, id);
        long purchaseCost=0;
        if (receive) foreach (var item in OrderItems(db, id))
        {
            var p = PurchasesData.ProductStock(db, item).Single();
            if (p.Stock + item.Quantity > StoreLimits.Stock) throw new StoreError("Stock limit exceeded.");
            if (p.Stock > 0 && p.Expiry != item.Expiry)
                throw new StoreError("Use a separate product for a different expiry date.");
            if (item.Expiry != null && string.CompareOrdinal(item.Expiry, Day(store.Now)) < 0)
                throw new StoreError("Cannot receive expired stock.");
            stock.ReceiveSerials(db, item, input);
            var cost = Round(p.Stock * p.Cost + item.Quantity * item.Cost, p.Stock + item.Quantity);
            PurchasesData.ReceiveStock(db, item, cost, id);
            stock.Move(db, user, item.Product, item.Quantity, "PO #" + no);
            purchaseCost=checked(purchaseCost+Round(item.Quantity*item.Cost,p.Weighted?1000:1));
        }
        if(receive)suppliers.AddSupplierEntry(db,user,PurchasesData.OrderSupplier(db, id)!,purchaseCost,"PO #"+no,id);
        store.Audit(db, user, "Purchase " + state, "#" + no);
        return true;
    });
}
