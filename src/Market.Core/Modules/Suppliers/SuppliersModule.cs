namespace Market.Core.Modules.Suppliers;

internal sealed class SuppliersModule(IStoreTransactions store) : ISuppliers, ISupplierPosting
{
    public List<Supplier> Suppliers(string user)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "purchasing", settlement: true);
        return db.Enabled("purchasing") ? SuppliersData.Suppliers(db)
            : SuppliersData.Balances(db).Where(b => b.Balance > 0).Select(b => b.Supplier).ToList();
    }

    public string SaveSupplier(string user, Supplier s) => store.Write(db =>
    {
        Demand(db, user, "purchasing");
        var name = Required(s.Name);
        store.Audit(db, user, "Supplier", name);
        var phone = string.IsNullOrWhiteSpace(s.Phone) ? "" : Required(s.Phone, 40);
        if (s.Id != null)
        {
            if (SuppliersData.UpdateSupplier(db, s.Id, name, phone) != 1)
                throw new StoreError("Supplier not found.");
            return s.Id;
        }
        var id = Key();
        SuppliersData.InsertSupplier(db, id, name, phone);
        return id;
    });

    static long SupplierOutstanding(StoreSession db, string supplier) =>
        SuppliersData.Balance(db, supplier);

    public List<SupplierBalance> SupplierBalances(string user)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "purchasing", settlement: true);
        var rows = SuppliersData.Balances(db);
        return db.Enabled("purchasing") ? rows : rows.Where(b => b.Balance > 0).ToList();
    }
    public List<SupplierEntry> SupplierLedger(string user, string supplier)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "purchasing", settlement: true);
        if (!db.Enabled("purchasing") && SupplierOutstanding(db, supplier) <= 0)
            throw new UnauthorizedAccessException();
        return SuppliersData.Ledger(db, supplier);
    }
    public void SupplierAdjustment(string user, string supplier, long amount, string reason) => store.Write(db =>
    {
        Demand(db, user, "purchasing", settlement: true);
        if (amount > 0) RequireFeature(db, "purchasing");
        if (amount == 0 || amount > StoreLimits.Tender || amount < -StoreLimits.Tender)
            throw new StoreError("Invalid supplier amount.");
        if (SuppliersData.SupplierCount(db, supplier) != 1)
            throw new StoreError("Supplier not found.");
        AddSupplierEntry(db, user, supplier, amount, Required(reason, 120), null);
        return true;
    });
    public void AddSupplierEntry(StoreSession db, string user, string supplier, long amount, string reason, string? purchase)
    {
        if (amount == 0) return;
        var balance = SupplierOutstanding(db, supplier);
        if (amount < 0 && balance < -amount) throw new StoreError("Payment exceeds supplier balance.");
        if (amount > 0 && balance > long.MaxValue - amount) throw new StoreError("Supplier balance exceeds the limit.");
        SuppliersData.AddEntry(db, supplier, user, amount, reason, purchase, store.Now);
        store.Audit(db, user, "Supplier balance", reason);
    }
}
