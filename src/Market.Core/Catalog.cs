using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop
{
    static readonly PasswordHasher<string> Hasher = new();

    static string Required(string? input, int limit = 80)
    {
        var s = input?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > limit || s.Any(char.IsControl))
            throw new StoreError($"Enter a value with 1 to {limit} characters.");
        return s;
    }

    public string? StoreName()
    {
        using var db = Open();
        return db.Value<string>("SELECT name FROM store");
    }

    static Staff Authorize(SqliteConnection db, string id, bool manager = false)
    {
        var staff = db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL FROM employee WHERE id=@p0 AND active=1",
            ReadStaff, id).SingleOrDefault() ?? throw new UnauthorizedAccessException();
        if (manager && !staff.Manager) throw new UnauthorizedAccessException();
        return staff;
    }

    static Staff ReadStaff(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetBoolean(2) || row.GetBoolean(4), row.GetBoolean(3), row.GetBoolean(2), row.GetInt32(5), row.GetBoolean(6));

    public Staff Me(string user)
    {
        using var db = Open();
        return Authorize(db, user);
    }

    public Staff SignIn(Login login)
    {
        using var db = Open();
        var entry = db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL,hash FROM employee WHERE name=@p0 AND active=1",
            r => (User: ReadStaff(r), Hash: r.GetString(7)), Required(login.Name, 40)).SingleOrDefault();
        if (entry.User == null || login.Password is not { Length: > 0 and <= 128 } ||
            Hasher.VerifyHashedPassword(entry.User.Id, entry.Hash, login.Password) == PasswordVerificationResult.Failed)
        {
            if (db.Value<long>("SELECT COUNT(*) FROM store") != 0) Audit(db, null, "Sign-in failed", "Invalid credentials");
            throw new StoreError("Incorrect username or password.");
        }
        Audit(db, entry.User.Id, "Sign in", entry.User.Name);
        return entry.User;
    }

    public void SignOut(string user)
    {
        using var db = Open();
        Audit(db, user, "Sign out", "Session ended");
    }

    public Staff Initialize(Setup setup) => Write(db =>
    {
        if (db.Value<long>("SELECT count(*) FROM store") > 0)
            throw new StoreError("Store already configured.");
        db.Run("INSERT INTO store VALUES(1,@p0,@p1)", Key(), Required(setup.Store));
        SaveBusiness(db,new BusinessSettings(setup.Store,setup.BusinessType));
        var owner = CreateUser(db, new(setup.Name, setup.Password), true);
        if (setup.Samples)
            foreach (var p in Samples)
                InsertProduct(db, owner.Id, p, p.Art);
        Audit(db, owner.Id, "Setup", owner.Name);
        return owner;
    });

    static Staff CreateUser(SqliteConnection db, Login login, bool manager)
    {
        var name = Required(login.Name, 40);
        if (login.Password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(login.Password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        var id = Key();
        db.Run("INSERT INTO employee(id,name,hash,manager) VALUES(@p0,@p1,@p2,@p3)",
            id, name, Hasher.HashPassword(id, login.Password), manager);
        return new Staff(id, name, manager, true, manager);
    }

    public Staff AddCashier(string user, Login login) => Write(db =>
    {
        RequireOwner(db, user);
        var created = CreateUser(db, login, false);
        Audit(db, user, "New cashier", created.Name);
        return created;
    });

    public bool SetActive(string user, string id, bool active) => Write(db =>
    {
        RequireOwner(db, user);
        var changed = db.Run("UPDATE employee SET active=@p0,epoch=epoch+1 WHERE id=@p1 AND manager=0", active, id) == 1;
        if (changed) Audit(db, user, active ? "Enable" : "Disable", db.Value<string>("SELECT name FROM employee WHERE id=@p0", id)!);
        return changed;
    });

    public List<Staff> Team(string user)
    {
        using var db = Open();
        RequireOwner(db, user);
        return db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL FROM employee ORDER BY manager DESC,name", ReadStaff);
    }

    public List<Supplier> Suppliers(string user)
    {
        using var db = Open();
        Authorize(db, user, true);
        return db.Query("SELECT id,name,phone FROM supplier ORDER BY name",
            r => new Supplier(r.GetString(0), r.GetString(1), r.GetString(2)));
    }

    public string SaveSupplier(string user, Supplier s) => Write(db =>
    {
        Authorize(db, user, true);
        Audit(db, user, "Supplier", Required(s.Name));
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

    public List<Product> Catalog(string user)
    {
        using var db = Open();
        var manager = Authorize(db, user).Manager;
        return db.Query("""
            SELECT id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision,brand,weighted,expiry,unit_label,track_stock,serialized,
                v.family,v.choice,COALESCE(w.months,0)
            FROM product p LEFT JOIN business_settings b ON b.singleton=1
            LEFT JOIN variant v ON v.product=p.id AND b.product_variants=1
            LEFT JOIN warranty_rule w ON w.product=p.id AND b.warranty_tracking=1 ORDER BY p.rowid
            """, r => new Product(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                manager ? r.GetInt64(4) : null, r.GetInt64(5), r.GetInt32(6), r.GetInt32(7),
                manager && !r.IsDBNull(8) ? r.GetString(8) : null, r.GetString(9), r.GetInt32(10), r.GetString(11), r.GetBoolean(12), r.IsDBNull(13) ? null : r.GetString(13),
                UnitLabel:r.GetString(14),TrackStock:r.GetBoolean(15),Serialized:r.GetBoolean(16),
                Family:r.IsDBNull(17)?null:r.GetString(17),Choice:r.IsDBNull(18)?null:r.GetString(18),WarrantyMonths:r.GetInt32(19)));
    }

    public string SaveProduct(string user, Product p) => Write(db =>
    {
        Authorize(db, user, true);
        return SaveProduct(db,user,p);
    });

    public int SaveProducts(string user,IReadOnlyList<Product> products)=>Write(db=>{
        Authorize(db,user,true);
        if(products.Count==0||products.Count>20000||products.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Barcode))||products.Select(p=>p.Barcode.Trim()).Distinct(StringComparer.Ordinal).Count()!=products.Count||
            products.Where(p=>p.Id!=null).Select(p=>p.Id).Distinct().Count()!=products.Count(p=>p.Id!=null))
            throw new StoreError("Check product quantities and duplicates.");
        foreach(var product in products)SaveProduct(db,user,product);
        return products.Count;
    });

    string SaveProduct(SqliteConnection db,string user,Product p)
    {
        if (p.Cost is null or < 0 or > StoreLimits.UnitPrice || p.Price is < 1 or > StoreLimits.UnitPrice ||
            p.Stock is < 0 or > StoreLimits.Stock || p.Minimum is < 0 or > StoreLimits.Stock)
            throw new StoreError("Check price, cost, stock and minimum values.");
        if(!p.TrackStock&&(p.Stock!=0||p.Minimum!=0||p.Weighted||!string.IsNullOrWhiteSpace(p.Expiry)||p.Supplier!=null))
            throw new StoreError("Services do not use stock, expiry, supplier or kilogram units.");
        p = p with { Expiry = Expiry(p.Expiry), Brand = string.IsNullOrWhiteSpace(p.Brand) ? "" : Required(p.Brand, 60),
            UnitLabel=p.Weighted?"":string.IsNullOrWhiteSpace(p.UnitLabel)?"":Required(p.UnitLabel,24) };
        Audit(db, user, p.Id == null ? "New product" : "Edit product", $"{p.Barcode} · {p.Name} · {p.Price} IQD");
        if (p.Id == null && p.Serialized) throw new StoreError("Save the product first, then assign serial numbers in Inventory.");
        if (p.Id == null) return InsertProduct(db, user, p, "box");
        var oldStock = db.Value<long>("SELECT stock FROM product WHERE id=@p0", p.Id);
        if (oldStock != p.Stock && db.Value<long>("SELECT serialized FROM product WHERE id=@p0",p.Id)==1)
            throw new StoreError("Use Serial numbers to change tracked stock.");
        if (db.Run("""
            UPDATE product SET name=@p0,barcode=@p1,category=@p2,cost=@p3,price=@p4,stock=@p5,
                minimum=@p6,supplier=@p7,brand=@p10,expiry=@p11,unit_label=@p13,revision=revision+1 WHERE id=@p8 AND revision=@p9 AND weighted=@p12 AND track_stock=@p14
            """, Required(p.Name), Required(p.Barcode, 64), Required(p.Category, 40), p.Cost, p.Price,
            p.Stock, p.Minimum, p.Supplier, p.Id, p.Revision, p.Brand, p.Expiry, p.Weighted,p.UnitLabel,p.TrackStock) != 1)
            throw new StoreError("Stock or product details changed. Refresh before editing.");
        Move(db, user, p.Id, p.Stock - oldStock, string.IsNullOrWhiteSpace(p.Reason) ? "Adjustment" : Required(p.Reason, 120));
        return p.Id;
    }

    string InsertProduct(SqliteConnection db, string user, Product p, string art)
    {
        var id = Key();
        db.Run("""
            INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum,supplier,art,brand,weighted,expiry,unit_label,track_stock)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14)
            """, id, Required(p.Barcode, 64), Required(p.Name), Required(p.Category, 40),
            p.Cost, p.Price, p.Stock, p.Minimum, p.Supplier, art, p.Brand, p.Weighted, p.Expiry,p.UnitLabel,p.TrackStock);
        Move(db, user, id, p.Stock, "Opening stock");
        return id;
    }

    void Move(SqliteConnection db, string user, string product, long delta, string reason, string? receipt = null)
    {
        if (delta != 0)
            db.Run("INSERT INTO movement VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                Key(), product, user, receipt, Now.ToString("O"), delta, reason);
    }

    static readonly Product[] Samples = [
        new(null,"1001","Fresh milk · 1 L","Dairy",1100,1500,32,5,null,"milk"),
        new(null,"1002","White bread","Bakery",650,1000,18,5,null,"bread"),
        new(null,"1003","Orange juice · 1 L","Drinks",1500,2250,24,6,null,"juice"),
        new(null,"1004","Spring water · 500 ml","Drinks",200,500,64,10,null,"water"),
        new(null,"1005","Basmati rice · 1 kg","Pantry",2100,3000,15,5,null,"rice"),
        new(null,"1006","Potato chips","Snacks",500,750,4,5,null,"chips"),
        new(null,"1007","Plain yogurt · 500 g","Dairy",850,1250,20,5,null,"yogurt"),
        new(null,"1008","Cola · 330 ml","Drinks",400,750,48,8,null,"cola"),
        new(null,"1009","Dark chocolate","Snacks",1000,1750,14,4,null,"cocoa"),
        new(null,"1010","Sunflower oil · 1 L","Pantry",2000,2750,3,4,null,"oil"),
        new(null,"1011","Butter croissant","Bakery",600,1000,12,4,null,"roll"),
        new(null,"1012","Black tea · 100 g","Pantry",1800,2500,25,6,null,"tea")
    ];
}
