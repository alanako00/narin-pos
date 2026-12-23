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
        var staff = db.Query("SELECT id,name,manager,active FROM employee WHERE id=@p0 AND active=1",
            ReadStaff, id).SingleOrDefault() ?? throw new UnauthorizedAccessException();
        if (manager && !staff.Manager) throw new UnauthorizedAccessException();
        return staff;
    }

    static Staff ReadStaff(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetBoolean(2), row.GetBoolean(3));

    public Staff Me(string user)
    {
        using var db = Open();
        return Authorize(db, user);
    }

    public Staff SignIn(Login login)
    {
        using var db = Open();
        var entry = db.Query("SELECT id,name,manager,active,hash FROM employee WHERE name=@p0 AND active=1",
            r => (User: ReadStaff(r), Hash: r.GetString(4)), Required(login.Name, 40)).SingleOrDefault();
        if (entry.User == null || login.Password is not { Length: > 0 and <= 128 } ||
            Hasher.VerifyHashedPassword(entry.User.Id, entry.Hash, login.Password) == PasswordVerificationResult.Failed)
            throw new StoreError("Incorrect username or password.");
        return entry.User;
    }

    public Staff Initialize(Setup setup) => Write(db =>
    {
        if (db.Value<long>("SELECT count(*) FROM store") > 0)
            throw new StoreError("Store already configured.");
        db.Run("INSERT INTO store VALUES(1,@p0,@p1)", Key(), Required(setup.Store));
        var owner = CreateUser(db, new(setup.Name, setup.Password), true);
        if (setup.Samples)
            foreach (var p in Samples)
                InsertProduct(db, owner.Id, p, p.Art);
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
        return new Staff(id, name, manager, true);
    }

    public Staff AddCashier(string user, Login login) => Write(db =>
    {
        Authorize(db, user, true);
        return CreateUser(db, login, false);
    });

    public bool SetActive(string user, string id, bool active) => Write(db =>
    {
        Authorize(db, user, true);
        return db.Run("UPDATE employee SET active=@p0 WHERE id=@p1 AND manager=0", active, id) == 1;
    });

    public List<Staff> Team(string user)
    {
        using var db = Open();
        Authorize(db, user, true);
        return db.Query("SELECT id,name,manager,active FROM employee ORDER BY manager DESC,name", ReadStaff);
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
            SELECT id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision
            FROM product ORDER BY rowid
            """, r => new Product(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                manager ? r.GetInt64(4) : null, r.GetInt64(5), r.GetInt32(6), r.GetInt32(7),
                manager && !r.IsDBNull(8) ? r.GetString(8) : null, r.GetString(9), r.GetInt32(10)));
    }

    public string SaveProduct(string user, Product p) => Write(db =>
    {
        Authorize(db, user, true);
        if (p.Cost is null or < 0 or > 100000000 || p.Price is < 1 or > 100000000 ||
            p.Stock is < 0 or > 1000000 || p.Minimum is < 0 or > 1000000)
            throw new StoreError("Check price, cost, stock and minimum values.");
        if (p.Id == null) return InsertProduct(db, user, p, "box");
        var oldStock = db.Value<long>("SELECT stock FROM product WHERE id=@p0", p.Id);
        if (db.Run("""
            UPDATE product SET name=@p0,barcode=@p1,category=@p2,cost=@p3,price=@p4,stock=@p5,
                minimum=@p6,supplier=@p7,revision=revision+1 WHERE id=@p8 AND revision=@p9
            """, Required(p.Name), Required(p.Barcode, 64), Required(p.Category, 40), p.Cost, p.Price,
            p.Stock, p.Minimum, p.Supplier, p.Id, p.Revision) != 1)
            throw new StoreError("Stock or product details changed. Refresh before editing.");
        Move(db, user, p.Id, p.Stock - oldStock, "Adjustment");
        return p.Id;
    });

    string InsertProduct(SqliteConnection db, string user, Product p, string art)
    {
        var id = Key();
        db.Run("""
            INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum,supplier,art)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
            """, id, Required(p.Barcode, 64), Required(p.Name), Required(p.Category, 40),
            p.Cost, p.Price, p.Stock, p.Minimum, p.Supplier, art);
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
