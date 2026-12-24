using System.IO.Compression;
using System.Xml.Linq;
using Market.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class UpgradeTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("narin-v2-").FullName;
    readonly Shop shop;
    readonly string owner;
    Product P => shop.Catalog(owner)[0];
    public UpgradeTests()
    {
        shop = new Shop(dir);
        owner = shop.Initialize(new("Trial", "Owner", "initial-password", true)).Id;
    }
    public void Dispose() => Directory.Delete(dir, true);
    static Payment Pay(Product p, int q, long cash, long discount = 0, long card = 0) =>
        new(Guid.NewGuid(), [new(p.Id!, q, p.Price)], cash, null, discount, card);
    static Payment Return(Product p, int q, Receipt original) => Pay(p, q, 0) with { Original = original.Id };
    string Year => DateTime.Now.ToString("yyyy");

    [Fact]
    public void WeightedPartialReturnsReverseMixedDiscountedPayments()
    {
        var id = shop.SaveProduct(owner, new(null, "001", "Tea", "Food", 1789, 3333, 1000, 25, null, Weighted: true));
        var p = shop.Catalog(owner).Single(x => x.Id == id);
        var sale = shop.Pay(owner, Pay(p, 755, 2000, 101, 1054));
        Assert.Equal(2415, sale.Total);
        Assert.Equal(639, sale.Change);
        var refunds = new[] { 234, 301, 220 }.Select(q => shop.Pay(owner, Return(p, q, sale))).ToList();
        Assert.Equal(sale.Total, refunds.Sum(x => x.Total));
        Assert.Equal(sale.Card, refunds.Sum(x => x.Card));
        Assert.Equal(0, shop.Report(owner, Year).Single().Profit);
        Assert.Equal(0, shop.Shifts(owner).Single().Expected);
        Assert.Equal(1000, shop.Catalog(owner).Single(x => x.Id == id).Stock);
        Assert.Throws<StoreError>(() => shop.Pay(owner, Return(p, 1, sale)));
    }

    [Fact]
    public void ReconciliationChargesOnlyDrawerExpenses()
    {
        var shift = shop.StartShift(owner, 5000);
        Assert.Throws<StoreError>(() => shop.StartShift(owner, 1));
        var sale = shop.Pay(owner, Pay(P, 2, 2500, 200, 1000));
        shop.Pay(owner, Return(P, 1, sale));
        var expense = new Expense(Guid.NewGuid(), "Fuel", 400, true);
        shop.Spend(owner, expense);
        Assert.Throws<SqliteException>(() => shop.Spend(owner, expense));
        shop.Spend(owner, new(Guid.NewGuid(), "Rent", 800, false));
        var closed = shop.CloseShift(owner, new(shift, 5400));
        Assert.Equal(5500, closed.Expected);
        Assert.Equal(-100, closed.Difference);
        Assert.Equal(500, closed.Card);
        Assert.Throws<StoreError>(() => shop.CloseShift(owner, new(shift, 10)));
        var day = shop.Report(owner, Year).Single();
        Assert.Equal(1200, day.Expenses);
        Assert.Equal(300, day.Profit);
        Assert.Equal(-900, day.AfterExpenses);
        Assert.Equal(day, shop.Report(owner, day.Day).Single());
        Assert.Throws<StoreError>(() => shop.Report(owner, "2025-02-30"));
    }

    [Fact]
    public void RolesAndPasswordRecovery()
    {
        var manager = shop.AddStaff(owner, new("Supervisor", "long-password", true));
        var cashier = shop.AddCashier(owner, new("Staff", "long-password"));
        Assert.True(manager.Manager);
        Assert.False(manager.Owner);
        Assert.Throws<UnauthorizedAccessException>(() => shop.Team(manager.Id));
        Assert.Throws<UnauthorizedAccessException>(() => shop.AddCashier(manager.Id, new("X", "password123")));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Backup(manager.Id));
        Assert.Throws<UnauthorizedAccessException>(() => shop.RecoveryCode(manager.Id, "long-password"));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Log(manager.Id));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Orders(cashier.Id));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Overview(cashier.Id, Year));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Spend(cashier.Id, new(Guid.NewGuid(), "X", 10, true)));
        shop.Spend(manager.Id, new(Guid.NewGuid(), "Fuel", 50, false));
        Assert.Equal(-50, shop.Report(manager.Id, Year).Single().AfterExpenses);
        shop.ChangePassword(owner, cashier.Id, new("initial-password", "updated-password"));
        Assert.Throws<StoreError>(() => shop.SignIn(new("Staff", "long-password")));
        Assert.Equal(1, shop.SignIn(new("Staff", "updated-password")).Epoch);
        var code = shop.RecoveryCode(owner, "initial-password");
        var request = new Reset("Owner", "renewed-password", code);
        Assert.Throws<StoreError>(() => shop.Recover(request with { Code = new string('0', 48) }));
        shop.Recover(request);
        Assert.Throws<StoreError>(() => shop.Recover(request));
        Assert.Throws<StoreError>(() => shop.SignIn(new("Owner", "initial-password")));
        Assert.Equal(1, shop.SignIn(new("Owner", request.Password)).Epoch);
        Assert.DoesNotContain(shop.Log(owner), x => x.Detail.Contains(code));
    }

    [Fact]
    public void OrderReceiveOnceAndMovementHistory()
    {
        var p = P;
        var supplier = shop.SaveSupplier(owner, new(null, "Market", ""));
        var id = Guid.NewGuid();
        shop.OrderStock(owner, new(id, supplier, [new(p.Id!, p.Stock, 1300)]));
        var order = shop.Orders(owner).Single();
        Assert.Equal("Pending", order.State);
        Assert.Equal(p.Stock, P.Stock);
        shop.FinishOrder(owner, order.Id, true);
        Assert.Equal(1200, P.Cost);
        Assert.Equal(64, P.Stock);
        Assert.Throws<StoreError>(() => shop.FinishOrder(owner, order.Id, true));
        Assert.Equal(64, shop.Movements(owner, p.Id).Sum(x => x.Delta));
        shop.SaveProduct(owner, P with { Brand = "Green", Stock = 51, Reason = "Damaged" });
        shop.RenameGroup(owner, new("brand", "Green", "Gold"));
        Assert.Equal("Gold", P.Brand);
        Assert.Contains(shop.Movements(owner), x => x.Reason == "Damaged" && x.Delta == -13);
        Assert.Throws<StoreError>(() => shop.SaveProduct(owner, P with { Weighted = true }));
    }

    [Fact]
    public void ExpiryAndInvalidTenderCannotChangeStock()
    {
        var p = P;
        foreach (var payment in new[] { Pay(p, 1, 0, 0, 1501), Pay(p, 1, 2000, -1), Pay(p, 1, 0, 1500), Pay(p, 1, 3000, 0, -1) })
            Assert.Throws<StoreError>(() => shop.Pay(owner, payment));
        shop.SaveProduct(owner, p with { Expiry = "2000-01-01" });
        Assert.Throws<StoreError>(() => shop.Pay(owner, Pay(p, 1, 1500)));
        Assert.Empty(shop.History(owner));
        Assert.Equal(p.Stock, P.Stock);
    }

    [Fact]
    public void OrderRollbackOnIncompatibleExpiry()
    {
        var second = shop.Catalog(owner)[1];
        var supplier = shop.SaveSupplier(owner, new(null, "Supplier", ""));
        shop.OrderStock(owner, new(Guid.NewGuid(), supplier, [new(P.Id!, 1, 0), new(second.Id!, 1, 0, "2099-12-31")]));
        var order = shop.Orders(owner).Single();
        Assert.Throws<StoreError>(() => shop.FinishOrder(owner, order.Id, true));
        Assert.Equal(32, P.Stock);
        shop.FinishOrder(owner, order.Id, false);
        Assert.Equal("Cancelled", shop.Orders(owner).Single().State);
    }

    [Fact]
    public void ExternalSnapshotRecoveryRejectsDamagedAndNonemptyTargets()
    {
        var usb = Directory.CreateDirectory(Path.Combine(dir, "usb")).FullName;
        shop.Pay(owner, Pay(P, 1, 1500));
        var backup = shop.Backup(owner, usb);
        var target = Path.Combine(dir, "recovered");
        var restored = Shop.Restore(backup, target);
        Assert.Single(restored.History(owner));
        Assert.Equal(P, restored.Catalog(owner)[0]);
        Assert.Throws<StoreError>(() => Shop.Restore(backup, target));
        File.WriteAllText(backup, "corrupt");
        Assert.Throws<SqliteException>(() => Shop.Restore(backup, Path.Combine(dir, "invalid")));
        Assert.Single(shop.History(owner));
    }

    [Fact]
    public void LegacyDataUpgradesWithoutChangingBalances()
    {
        var legacy = Directory.CreateDirectory(Path.Combine(dir, "legacy")).FullName;
        using (var db = new SqliteConnection($"Data Source={legacy}/market.db;Pooling=False"))
        {
            db.Open();
            using var sql = db.CreateCommand();
            using var script = new StreamReader(typeof(Shop).Assembly.GetManifestResourceStream("Market.Core.Schema.sql")!);
            sql.CommandText = script.ReadToEnd() + """
                INSERT INTO store VALUES(1,'b','Store');
                INSERT INTO employee VALUES('u','Owner','fake',1,1);
                INSERT INTO product VALUES('p','001','Bread','Food',500,1000,1,0,NULL,'box',1);
                INSERT INTO receipt VALUES(1,'r','b','u',NULL,'2025-01-01','2025-01-01',1000,1200,'{}');
                INSERT INTO line VALUES('r','p','Bread','001',1,1000,500);
                INSERT INTO movement VALUES('m','p','u',NULL,'2025-01-01',2,'Opening');
                INSERT INTO movement VALUES('n','p','u','r','2025-01-01',-1,'Sale');
                """;
            sql.ExecuteNonQuery();
        }
        var upgraded = new Shop(legacy);
        Assert.True(upgraded.Me("u").Owner);
        Assert.Equal(200, upgraded.Details("u", "r").Change);
        Assert.Equal(500, upgraded.Report("u", "2025").Single().Profit);
        Assert.Equal(1, upgraded.Catalog("u").Single().Stock);
        Assert.Single(Directory.GetFiles(Path.Combine(legacy, "backups"), "before-upgrade-*.db"));
        Assert.Single(new Shop(legacy).History("u"));
    }

    [Fact]
    public void EmptyLegacyStoreUpgradesAndAllowsInitialSetup()
    {
        var legacy = Directory.CreateDirectory(Path.Combine(dir, "empty-legacy")).FullName;
        using (var db = new SqliteConnection($"Data Source={legacy}/market.db;Pooling=False"))
        {
            db.Open();
            using var sql = db.CreateCommand();
            using var script = new StreamReader(typeof(Shop).Assembly.GetManifestResourceStream("Market.Core.Schema.sql")!);
            sql.CommandText = script.ReadToEnd();
            sql.ExecuteNonQuery();
        }
        var upgraded = new Shop(legacy);
        Assert.Null(upgraded.StoreName());
        Assert.Single(Directory.GetFiles(Path.Combine(legacy, "backups"), "before-upgrade-*.db"));
        var admin = upgraded.Initialize(new("New store", "Owner", "initial-password", false));
        Assert.True(admin.Owner);
        Assert.Equal("New store", new Shop(legacy).StoreName());
    }

    [Fact]
    public void VersionTwoUpgradePreservesReferencedProductsAndExpandsStock()
    {
        var legacy = Directory.CreateDirectory(Path.Combine(dir, "version-two")).FullName;
        using (var db = new SqliteConnection($"Data Source={legacy}/market.db;Pooling=False"))
        {
            db.Open();
            using var sql = db.CreateCommand();
            foreach (var scriptName in new[] {"Schema", "Upgrade"})
            {
                using var script = new StreamReader(typeof(Shop).Assembly.GetManifestResourceStream($"Market.Core.{scriptName}.sql")!);
                sql.CommandText = script.ReadToEnd();
                sql.ExecuteNonQuery();
            }
            sql.CommandText = """
                INSERT INTO store VALUES(1,'b','Store');
                INSERT INTO employee(id,name,hash,manager) VALUES('u','Owner','fake',1);
                INSERT INTO supplier VALUES('s','Supplier','');
                INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum,supplier)
                    VALUES('p','001','Bread','Food',500,1000,1,0,'s');
                INSERT INTO receipt(number,id,branch,employee,occurred,day,total,cash,request)
                    VALUES(1,'r','b','u','2025-01-01','2025-01-01',1000,1200,'{}');
                INSERT INTO line(receipt,product,name,barcode,quantity,price,cost,net,basis)
                    VALUES('r','p','Bread','001',1,1000,500,1000,500);
                INSERT INTO movement VALUES('m','p','u',NULL,'2025-01-01',2,'Opening');
                INSERT INTO movement VALUES('n','p','u','r','2025-01-01',-1,'Sale');
                INSERT INTO purchase(number,id,supplier,employee,created,state)
                    VALUES(1,'po','s','u','2025-01-01','Pending');
                INSERT INTO purchase_item VALUES('po','p',1000000,500,NULL);
                """;
            sql.ExecuteNonQuery();
        }
        var upgraded = new Shop(legacy);
        Assert.Equal(1000, upgraded.Details("u", "r").Total);
        Assert.Equal(1, upgraded.Catalog("u").Single().Stock);
        upgraded.FinishOrder("u", "po", true);
        var item = upgraded.Catalog("u").Single();
        Assert.Equal(1000001, item.Stock);
        upgraded.SaveProduct("u", item with {Stock=StoreLimits.Stock, Price=StoreLimits.UnitPrice, Cost=StoreLimits.UnitPrice});
        Assert.Equal(StoreLimits.Stock, upgraded.Catalog("u").Single().Stock);
        Assert.Single(Directory.GetFiles(Path.Combine(legacy,"backups"),"before-upgrade-*.db"));
        var copy = Shop.Restore(upgraded.Backup("u"),Path.Combine(dir,"expanded-recovery"));
        Assert.Equal(StoreLimits.Stock, copy.Catalog("u").Single().Stock);
        Assert.Equal(1000, copy.Details("u","r").Total);
    }

    [Fact]
    public void ExpandedSaleAndRefundKeepExactLargeAmounts()
    {
        var items=new List<Item>();
        for(int i=0;i<StoreLimits.TransactionLines;i++)
        {
            var id=shop.SaveProduct(owner,new(null,$"large-{i}",$"Bulk {i}","Wholesale",
                300000000,StoreLimits.UnitPrice,StoreLimits.Stock,0,null));
            items.Add(new Item(id,10000,StoreLimits.UnitPrice));
        }
        var excess=items.ToArray();
        excess[0]=excess[0] with {Quantity=10001};
        Assert.Throws<StoreError>(()=>shop.Pay(owner,new Payment(Guid.NewGuid(),excess,StoreLimits.Tender)));
        const long discount=1_000_000_000_000_000;
        const long card=2_000_000_000_000_000;
        var sale=shop.Pay(owner,new Payment(Guid.NewGuid(),items.ToArray(),StoreLimits.Tender-card,null,discount,card));
        Assert.Equal(StoreLimits.TransactionLines,sale.Items!.Count);
        Assert.Equal(4_000_000_000_000_000,sale.Total);
        Assert.Equal(4_000_000_000_000_000,sale.Change);
        var refund=shop.Pay(owner,new Payment(Guid.NewGuid(),items.Select(x=>x with {Quantity=5000}).ToArray(),0,sale.Id));
        Assert.Equal(2_000_000_000_000_000,refund.Total);
        Assert.Equal(1_000_000_000_000_000,refund.Card);
        Assert.Equal(StoreLimits.Stock-5000,shop.Catalog(owner).Single(x=>x.Id==items[0].Id).Stock);
    }

    [Fact]
    public void WorkbookContainsXmlSheetsAndLiteralProductNames()
    {
        shop.SaveProduct(owner, P with { Name = "=1+2" });
        var data = shop.Overview(owner, Year);
        using var zip = new ZipArchive(new MemoryStream(Workbook.Export(data, Year)));
        Assert.Equal(6, zip.Entries.Count(x => x.FullName.StartsWith("xl/worksheets/")));
        foreach (var part in zip.Entries)
        {
            using var stream = part.Open();
            var xml = XDocument.Load(stream);
            Assert.DoesNotContain(xml.Descendants(), x => x.Name.LocalName == "f");
            if (part.FullName.EndsWith("sheet4.xml")) Assert.Contains("=1+2", xml.ToString());
        }
    }

    [Fact]
    public void FinalGramRetainsRefundAfterRounding()
    {
        var id = shop.SaveProduct(owner, new(null, "0009", "Sugar", "Pantry", 100, 200, 10, 0, null, Weighted: true));
        var p = shop.Catalog(owner).Single(x => x.Id == id);
        var sale = shop.Pay(owner, Pay(p, 10, 2));
        Assert.Equal(1, shop.Pay(owner, Return(p, 9, sale)).Total);
        Assert.Equal(1, shop.Pay(owner, Return(p, 1, sale)).Total);
        Assert.Equal(0, shop.Report(owner, Year).Single().Profit);
    }

    [Fact]
    public async Task ParallelReplayCreatesOneMovementAndOneReceipt()
    {
        var p = P;
        var payment = Pay(p, 1, p.Price);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => shop.Pay(owner, payment))));
        Assert.Single(results.Select(r => r.Id).Distinct());
        Assert.Single(shop.History(owner));
        Assert.Equal(31, P.Stock);
        Assert.Single(shop.Movements(owner, p.Id), x => x.Delta < 0);
    }

    [Fact]
    public void MultiLineDiscountAndRefundInReverseOrder()
    {
        var p = P;
        var second = shop.Catalog(owner)[1];
        var sale = shop.Pay(owner, new(Guid.NewGuid(), [new(p.Id!, 2, p.Price), new(second.Id!, 3, second.Price)], 1999, null, 1, 4000));
        Assert.Equal(5999, sale.Items!.Sum(x => x.Net));
        var returned = new[] { second, second, p, p, second }.Select(x => shop.Pay(owner, Return(x, 1, sale))).ToList();
        Assert.Equal(4000, returned.Sum(x => x.Card));
        Assert.Equal(1999, returned.Sum(x => x.Cash));
        Assert.Equal(0, shop.Report(owner, Year).Single().Profit);
        Assert.Equal(0, shop.Shifts(owner).Single().Expected);
    }

    [Fact]
    public void RejectLogicallyInconsistentSnapshot()
    {
        var backup = shop.Backup(owner);
        using (var db = new SqliteConnection($"Data Source={backup};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE product SET stock=123";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<StoreError>(() => Shop.Restore(backup, Path.Combine(dir, "recovered")));
        Assert.Equal(32, P.Stock);
    }
}
