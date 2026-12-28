namespace Market.Core.Infrastructure;

internal static class SuppliersData
{
    internal static List<Supplier> Suppliers(StoreSession db) =>
        db.Connection.Query("SELECT id,name,phone FROM supplier ORDER BY name",
            r => new Supplier(r.GetString(0), r.GetString(1), r.GetString(2)));

    internal static int UpdateSupplier(StoreSession db, string id, string name, string phone) =>
        db.Connection.Run("UPDATE supplier SET name=@p0,phone=@p1 WHERE id=@p2",
                name, phone, id);

    internal static int InsertSupplier(StoreSession db, string id, string name, string phone) =>
        db.Connection.Run("INSERT INTO supplier VALUES(@p0,@p1,@p2)", id, name, phone);

    internal static long Balance(StoreSession db, string supplier) =>
        db.Connection.Value<long>("SELECT COALESCE(SUM(amount),0) FROM supplier_ledger WHERE supplier=@p0", supplier);

    internal static List<SupplierBalance> Balances(StoreSession db) =>
        db.Connection.Query("""
            SELECT s.id,s.name,s.phone,COALESCE((SELECT SUM(amount) FROM supplier_ledger WHERE supplier=s.id),0)
            FROM supplier s ORDER BY s.name
            """, r => new SupplierBalance(new Supplier(r.GetString(0), r.GetString(1), r.GetString(2)), r.GetInt64(3)));

    internal static List<SupplierEntry> Ledger(StoreSession db, string supplier) =>
        db.Connection.Query("""
            SELECT l.id,l.occurred,l.amount,l.reason,e.name FROM supplier_ledger l
            JOIN employee e ON e.id=l.employee WHERE l.supplier=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """, r => new SupplierEntry(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetString(4)), supplier);

    internal static long SupplierCount(StoreSession db, string supplier) =>
        db.Connection.Value<long>("SELECT count(*) FROM supplier WHERE id=@p0", supplier);

    internal static int AddEntry(StoreSession db, string supplier, string user, long amount, string reason, string? purchase, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO supplier_ledger VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
            Key(), supplier, user, timestamp.ToString("O"), amount, reason, purchase);
}
