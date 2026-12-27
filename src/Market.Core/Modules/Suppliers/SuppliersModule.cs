using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Suppliers;

internal sealed class SuppliersModule(StoreDatabase store) : ISuppliers, ISupplierPosting
{
    public List<Supplier> Suppliers(string user)
    {
        using var db = store.Open();
        Authorize(db, user, true);
        return db.Query("SELECT id,name,phone FROM supplier ORDER BY name",
            r => new Supplier(r.GetString(0), r.GetString(1), r.GetString(2)));
    }

    public string SaveSupplier(string user, Supplier s) => store.Write(db =>
    {
        Authorize(db, user, true);
        store.Audit(db, user, "Supplier", Required(s.Name));
        var phone = string.IsNullOrWhiteSpace(s.Phone) ? "" : Required(s.Phone, 40);
        if (s.Id != null)
        {
            if (db.Run("UPDATE supplier SET name=@p0,phone=@p1 WHERE id=@p2",
                Required(s.Name), phone, s.Id) != 1)
                throw new StoreError("Supplier not found.");
            return s.Id;
        }
        var id = Key();
        db.Run("INSERT INTO supplier VALUES(@p0,@p1,@p2)", id, Required(s.Name), phone);
        return id;
    });

    static long SupplierOutstanding(SqliteConnection db,string supplier)=>
        db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM supplier_ledger WHERE supplier=@p0",supplier);

    public List<SupplierBalance> SupplierBalances(string user)
    {
        using var db=store.Open();
        Authorize(db,user,true);
        return db.Query("""
            SELECT s.id,s.name,s.phone,COALESCE((SELECT SUM(amount) FROM supplier_ledger WHERE supplier=s.id),0)
            FROM supplier s ORDER BY s.name
            """,r=>new SupplierBalance(new Supplier(r.GetString(0),r.GetString(1),r.GetString(2)),r.GetInt64(3)));
    }
    public List<SupplierEntry> SupplierLedger(string user,string supplier)
    {
        using var db=store.Open();
        Authorize(db,user,true);
        return db.Query("""
            SELECT l.id,l.occurred,l.amount,l.reason,e.name FROM supplier_ledger l
            JOIN employee e ON e.id=l.employee WHERE l.supplier=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """,r=>new SupplierEntry(r.GetString(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.GetString(4)),supplier);
    }
    public void SupplierAdjustment(string user,string supplier,long amount,string reason)=>store.Write(db=>{
        Authorize(db,user,true);
        if(amount==0||amount>StoreLimits.Tender||amount< -StoreLimits.Tender)
            throw new StoreError("Invalid supplier amount.");
        if(db.Value<long>("SELECT count(*) FROM supplier WHERE id=@p0",supplier)!=1)
            throw new StoreError("Supplier not found.");
        AddSupplierEntry(db,user,supplier,amount,Required(reason,120),null);
        return true;
    });
    public void AddSupplierEntry(SqliteConnection db,string user,string supplier,long amount,string reason,string? purchase)
    {
        if(amount==0)return;
        var balance=SupplierOutstanding(db,supplier);
        if(amount<0&&balance< -amount)throw new StoreError("Payment exceeds supplier balance.");
        if(amount>0&&balance>long.MaxValue-amount)throw new StoreError("Supplier balance exceeds the limit.");
        db.Run("INSERT INTO supplier_ledger VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
            Key(),supplier,user,store.Now.ToString("O"),amount,reason,purchase);
        store.Audit(db,user,"Supplier balance",reason);
    }
}
