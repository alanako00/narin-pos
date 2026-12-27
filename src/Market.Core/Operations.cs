using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Market.Core;

public sealed partial class Shop
{
    public List<HeldSale> HeldSales(string user)
    {
        using var db=Open();
        Authorize(db,user);
        return db.Query("SELECT id,label,updated,items FROM held_sale WHERE employee=@p0 ORDER BY updated DESC",
            r=>new HeldSale(r.GetString(0),r.GetString(1),r.GetString(2),JsonSerializer.Deserialize<Item[]>(r.GetString(3))!),user);
    }

    public string HoldSale(string user,string? id,string label,Item[] items)=>Write(db=>{
        Authorize(db,user);
        if(items.Length==0||items.Length>StoreLimits.TransactionLines||items.DistinctBy(x=>x.Id).Count()!=items.Length||
            items.Any(x=>x.Quantity<1||x.Quantity>StoreLimits.Stock))
            throw new StoreError("Check product quantities and duplicates.");
        var name=Required(label,80);
        var json=JsonSerializer.Serialize(items);
        var key=id??Key();
        if(id==null)
            db.Run("INSERT INTO held_sale VALUES(@p0,@p1,@p2,@p3,@p4)",key,user,name,Now.ToString("O"),json);
        else if(db.Run("UPDATE held_sale SET label=@p0,updated=@p1,items=@p2 WHERE id=@p3 AND employee=@p4",
            name,Now.ToString("O"),json,key,user)!=1)throw new StoreError("Held sale not found.");
        Audit(db,user,"Hold sale",name);
        return key;
    });

    public void DiscardHeldSale(string user,string id)=>Write(db=>{
        Authorize(db,user);
        if(db.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1",id,user)!=1)
            throw new StoreError("Held sale not found.");
        Audit(db,user,"Discard held sale",id);
        return true;
    });

    static long SupplierOutstanding(SqliteConnection db,string supplier)=>
        db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM supplier_ledger WHERE supplier=@p0",supplier);

    public List<SupplierBalance> SupplierBalances(string user)
    {
        using var db=Open();
        Authorize(db,user,true);
        return db.Query("""
            SELECT s.id,s.name,s.phone,COALESCE((SELECT SUM(amount) FROM supplier_ledger WHERE supplier=s.id),0)
            FROM supplier s ORDER BY s.name
            """,r=>new SupplierBalance(new Supplier(r.GetString(0),r.GetString(1),r.GetString(2)),r.GetInt64(3)));
    }
    public List<SupplierEntry> SupplierLedger(string user,string supplier)
    {
        using var db=Open();
        Authorize(db,user,true);
        return db.Query("""
            SELECT l.id,l.occurred,l.amount,l.reason,e.name FROM supplier_ledger l
            JOIN employee e ON e.id=l.employee WHERE l.supplier=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """,r=>new SupplierEntry(r.GetString(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.GetString(4)),supplier);
    }
    public void SupplierAdjustment(string user,string supplier,long amount,string reason)=>Write(db=>{
        Authorize(db,user,true);
        if(amount==0||amount>StoreLimits.Tender||amount< -StoreLimits.Tender)
            throw new StoreError("Invalid supplier amount.");
        if(db.Value<long>("SELECT count(*) FROM supplier WHERE id=@p0",supplier)!=1)
            throw new StoreError("Supplier not found.");
        AddSupplierEntry(db,user,supplier,amount,Required(reason,120),null);
        return true;
    });
    void AddSupplierEntry(SqliteConnection db,string user,string supplier,long amount,string reason,string? purchase)
    {
        if(amount==0)return;
        var balance=SupplierOutstanding(db,supplier);
        if(amount<0&&balance< -amount)throw new StoreError("Payment exceeds supplier balance.");
        if(amount>0&&balance>long.MaxValue-amount)throw new StoreError("Supplier balance exceeds the limit.");
        db.Run("INSERT INTO supplier_ledger VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
            Key(),supplier,user,Now.ToString("O"),amount,reason,purchase);
        Audit(db,user,"Supplier balance",reason);
    }

    public byte[]? ProductImage(string user,string product)
    {
        using var db=Open();
        Authorize(db,user);
        return db.Value<byte[]>("SELECT image FROM product_image WHERE product=@p0",product);
    }
    public void SaveProductImage(string user,string product,byte[]? image)=>Write(db=>{
        Authorize(db,user,true);
        if(db.Value<long>("SELECT count(*) FROM product WHERE id=@p0",product)!=1)
            throw new StoreError("Product not found.");
        if(image==null)db.Run("DELETE FROM product_image WHERE product=@p0",product);
        else
        {
            if(image.Length is <1 or >1048576)throw new StoreError("Image must be smaller than 1 MB.");
            db.Run("INSERT INTO product_image VALUES(@p0,@p1) ON CONFLICT(product) DO UPDATE SET image=excluded.image",product,image);
        }
        return true;
    });

    public string AutomaticBackup(string folder)
    {
        using var db=Open();
        var branch=db.Value<string>("SELECT branch FROM store");
        if(string.IsNullOrEmpty(branch))throw new StoreError("Set up your store first.");
        if(branch.Length>80||branch.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'&&c!='_'))
            throw new StoreError("Invalid store identifier.");
        if(!Directory.Exists(folder))throw new StoreError("Backup folder is unavailable.");
        lock(backupLock)
        {
            var path=Path.Combine(folder,$"narin-{branch}-{Now:yyyy-MM-dd-HH}.db");
            if(!File.Exists(path))CopyVerified(db,path);
            else
            {
                using var existing=Connect(path,true);
                Check(existing,true);
                if(existing.Value<string>("SELECT branch FROM store")!=branch)throw new StoreError("Backup belongs to another store.");
            }
            return path;
        }
    }
}
