using System.IO.Compression;
using System.Xml.Linq;
using Market.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class UpgradeTests : IDisposable
{
    [Fact]
    public void BusinessSettingsAndServicesPreserveInventoryAndReceiptUnits()
    {
        var original=P;
        var settings=new BusinessSettings("Repair company","Repairs, design & installation",false,false,true,false,false,
            DefaultTrackStock:false,HeldSales:false,BarcodeLabels:false,ProductImages:true);
        shop.SetBusinessSettings(owner,settings);
        Assert.Equal(settings,new Shop(dir).GetBusinessSettings());
        var renamed=settings with {Type="My own custom business"};
        shop.SetBusinessSettings(owner,renamed);
        Assert.Equal(renamed,shop.GetBusinessSettings());
        shop.SetBusinessSettings(owner,settings);
        Assert.Equal("Repair company",shop.StoreName());
        Assert.True(shop.Catalog(owner).Single(x=>x.Id==original.Id).TrackStock);
        var serviceId=shop.SaveProduct(owner,new(null,"INSTALL","Installation","Services",500,15000,0,0,null,
            UnitLabel:"job",TrackStock:false));
        var service=shop.Catalog(owner).Single(x=>x.Id==serviceId);
        var sale=shop.Pay(owner,new Payment(Guid.NewGuid(),[new(serviceId,2,service.Price),new(original.Id!,1,original.Price)],31500));
        Assert.Equal(30000,sale.Items!.Single(x=>x.Id==serviceId).Net);
        Assert.Equal("job",sale.Items!.Single(x=>x.Id==serviceId).UnitLabel);
        Assert.Equal(0,shop.Catalog(owner).Single(x=>x.Id==serviceId).Stock);
        Assert.Equal(original.Stock-1,shop.Catalog(owner).Single(x=>x.Id==original.Id).Stock);
        Assert.Empty(shop.Movements(owner,serviceId));
        Assert.Throws<StoreError>(()=>shop.CompleteStocktake(owner,[new(serviceId,service.Revision,1)]));
        shop.SaveProduct(owner,service with {UnitLabel="visit"});
        Assert.Equal("job",shop.Details(owner,sale.Id).Items!.Single(x=>x.Id==serviceId).UnitLabel);
        shop.Pay(owner,new Payment(Guid.NewGuid(),[new(serviceId,1,service.Price)],0,sale.Id));
        Assert.Equal(0,shop.Catalog(owner).Single(x=>x.Id==serviceId).Stock);
        Assert.DoesNotContain(shop.Overview(owner,DateTime.Today.ToString("yyyy")).Stock,x=>x.Barcode=="INSTALL");
        var cashier=shop.AddCashier(owner,new("Worker","initial-password"));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SetBusinessSettings(cashier.Id,settings));
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(dir,"business-restored"));
        Assert.Equal(settings,restored.GetBusinessSettings());
    }

    [Fact]
    public void BatchImportPriceAndStocktakingAreAtomicAndKeepHistory()
    {
        var original=P;
        var sale=shop.Pay(owner,Pay(original,1,original.Price));
        var current=shop.Catalog(owner).Single(x=>x.Id==original.Id);
        var prices=shop.PreviewPrices(owner,new([current.Id!],"increasePercent",10m));
        Assert.Equal(1650,prices.Single().Price);
        shop.SaveProducts(owner,prices);
        Assert.Equal(1500,shop.Details(owner,sale.Id).Total);
        Assert.Throws<StoreError>(()=>shop.CompleteStocktake(owner,[new(current.Id!,current.Revision,100)]));
        current=shop.Catalog(owner).Single(x=>x.Id==original.Id);
        shop.CompleteStocktake(owner,[new(current.Id!,current.Revision,42)]);
        Assert.Equal(42,shop.Catalog(owner).Single(x=>x.Id==original.Id).Stock);
        Assert.Contains(shop.Movements(owner,current.Id),x=>x.Reason=="Stocktaking"&&x.Delta==42-current.Stock);
        var stocktake=shop.Stocktakes(owner).Single();
        Assert.Equal(42,shop.StocktakeDetails(owner,stocktake.Id).Single().Actual);

        using var workbook=new MemoryStream();
        workbook.Write(CatalogExcel.Template());
        using(var zip=new ZipArchive(workbook,ZipArchiveMode.Update,true))
        {
            var entry=zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using(var stream=entry.Open())document=XDocument.Load(stream);
            XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            string[] values=["000123","Import item","Grocery","100","200","15","2027-01-05"];
            document.Root!.Element(ns+"sheetData")!.Add(new XElement(ns+"row",new XAttribute("r",2),
                values.Select((text,i)=>new XElement(ns+"c",new XAttribute("r",$"{(char)('A'+i)}2"),new XAttribute("t","inlineStr"),
                    new XElement(ns+"is",new XElement(ns+"t",text))))));
            entry.Delete();
            using var output=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();document.Save(output);
        }
        var imported=shop.PreviewImport(owner,new(workbook.ToArray(),false)).Single();
        Assert.Null(imported.Error);Assert.Equal("000123",imported.Product!.Barcode);
        shop.SaveProducts(owner,[imported.Product]);
        Assert.Equal(15,shop.Catalog(owner).Single(x=>x.Barcode=="000123").Stock);
        Assert.Equal("Skipped",shop.PreviewImport(owner,new(workbook.ToArray(),false)).Single().Action);
        var existing=shop.Catalog(owner).Single(x=>x.Id==original.Id);
        Assert.Throws<StoreError>(()=>shop.SaveProducts(owner,[existing with {Price=2000},imported.Product with {Barcode="bad",Price=0}]));
        Assert.Equal(existing.Price,shop.Catalog(owner).Single(x=>x.Id==original.Id).Price);
        shop.SetReceiptSettings(owner,new("Market","Street","123","Thank you",[1,2,3]));
        var copy=Shop.Restore(shop.Backup(owner),Path.Combine(dir,"custom-copy"));
        Assert.Equal("Market",copy.GetReceiptSettings(owner).Title);
        Assert.Equal(new byte[]{1,2,3},copy.GetReceiptSettings(owner).Logo);
    }

    [Fact]
    public void PromotionsCreditRepaymentsAndReturnsReconcile()
    {
        var p=P;var customer=shop.SaveCustomer(owner,new(null,"Credit customer",""));
        shop.SavePromotion(owner,new(p.Id!,10,DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"),DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")));
        var items=new[]{new Item(p.Id!,2,p.Price)};
        var quote=shop.Quote(owner,items,0,10,true);
        Assert.Equal(2430,quote.Total);
        var request=new Payment(Guid.NewGuid(),items,430,null,0,0,Customer:customer,Credit:2000,Percent:10,ApplyOffers:true,ExpectedTotal:quote.Total);
        var sale=shop.Pay(owner,request);
        Assert.Equal(2000,sale.Credit);Assert.Equal(430,sale.Cash);Assert.Equal(0,sale.Change);
        Assert.Equal(sale.Id,shop.Pay(owner,request).Id);
        Assert.Equal(2000,shop.Customers(owner).Single().Balance);
        var payment=Guid.NewGuid();
        shop.RepayCustomer(owner,customer,payment,500,250);
        shop.RepayCustomer(owner,customer,payment,500,250);
        Assert.Equal(1250,shop.Customers(owner).Single().Balance);
        Assert.Equal(930,shop.Shifts(owner).Single().Expected);
        var refund=shop.Pay(owner,new Payment(Guid.NewGuid(),[new(p.Id!,1,p.Price)],0,sale.Id));
        Assert.Equal(1000,refund.Credit);Assert.Equal(215,refund.Cash);
        Assert.Equal(250,shop.Customers(owner).Single().Balance);
        var rest=shop.Pay(owner,new Payment(Guid.NewGuid(),[new(p.Id!,1,p.Price)],0,sale.Id));
        Assert.Equal(250,rest.Credit);Assert.Equal(965,rest.Cash);
        Assert.Equal(0,shop.Customers(owner).Single().Balance);
        var report=shop.Report(owner,DateTime.Today.ToString("yyyy")).Single();
        Assert.Equal(0,report.Net);Assert.Equal(500,report.CashRepayments);Assert.Equal(250,report.CardRepayments);
        Assert.Equal(-250,shop.Shifts(owner).Single().Expected);
        var backup=shop.Backup(owner);
        Assert.Equal(0,Shop.Restore(backup,Path.Combine(dir,"credit-copy")).Customers(owner).Single().Balance);
    }

    [Fact]
    public void HeldSalesSupplierBalancesAndImagesSurviveBackup()
    {
        var p=P;
        var held=shop.HoldSale(owner,null,"Basket",[new Item(p.Id!,2,p.Price)]);
        Assert.Equal(p.Stock,P.Stock);
        Assert.Equal(held,new Shop(dir).HeldSales(owner).Single().Id);
        var supplier=shop.SaveSupplier(owner,new(null,"Vendor",""));
        shop.OrderStock(owner,new(Guid.NewGuid(),supplier,[new(p.Id!,3,1000)]));
        var order=shop.Orders(owner).Single();
        shop.FinishOrder(owner,order.Id,true);
        Assert.Equal(3000,shop.SupplierBalances(owner).Single().Balance);
        shop.SupplierAdjustment(owner,supplier,-1000,"Payment");
        Assert.Equal(2000,shop.SupplierBalances(owner).Single().Balance);
        Assert.Throws<StoreError>(()=>shop.SupplierAdjustment(owner,supplier,-2001,"Payment"));
        shop.SaveProductImage(owner,p.Id!,[1,2,3]);
        var destination=Directory.CreateDirectory(Path.Combine(dir,"auto")).FullName;
        var backup=shop.AutomaticBackup(destination);
        Assert.Equal(backup,shop.AutomaticBackup(destination));
        var restored=Shop.Restore(backup,Path.Combine(dir,"restore-operations"));
        Assert.Equal(held,restored.HeldSales(owner).Single().Id);
        Assert.Equal(2000,restored.SupplierBalances(owner).Single().Balance);
        Assert.Equal(new byte[]{1,2,3},restored.ProductImage(owner,p.Id!));
        var sale=shop.Pay(owner,new Payment(Guid.NewGuid(),[new(p.Id!,2,p.Price)],2*p.Price,Held:held));
        Assert.Empty(shop.HeldSales(owner));
        Assert.Equal(2*p.Price,sale.Total);
        Assert.Equal(p.Stock+1,P.Stock);
    }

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
