using System.Text.Json;
using Market.Core;
using Market.Desktop;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class TrackingTests : IDisposable
{
    readonly string root=Directory.CreateTempSubdirectory("narin-tracking-").FullName;
    readonly Shop shop;
    readonly string owner;
    readonly string id;
    Product Product=>shop.Catalog(owner).Single(p=>p.Id==id);
    public TrackingTests()
    {
        shop=new Shop(root);
        owner=shop.Initialize(new("Test store","Owner","initial-password",false)).Id;
        id=shop.SaveProduct(owner,new(null,"0001","Phone","Goods",600,1000,2,1,null));
    }
    public void Dispose()=>Directory.Delete(root,true);
    void Enable()
    {
        shop.SetBusinessSettings(owner,shop.GetBusinessSettings() with { SerialTracking=true });
        Change("enable","a-01","a-02");
    }
    void Change(string action,params string[] codes)=>shop.ChangeSerials(owner,new(id,Product.Revision,action,codes));
    Payment Pay(params string[] codes)=>new(Guid.NewGuid(),[new(id,codes.Length,1000,codes)],codes.Length*1000);
    Payment Refund(Receipt receipt,string code)=>Pay(code) with { Original=receipt.Id,Cash=0 };

    [Fact]
    public void TrackingIsOptionalAndStockCannotBypassTheRegister()
    {
        Assert.False(shop.GetBusinessSettings().SerialTracking);
        Assert.Throws<StoreError>(()=>Change("enable","a","b"));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Pay("a")));
        Enable();
        Assert.True(Product.Serialized);
        Assert.Throws<StoreError>(()=>shop.SetBusinessSettings(owner,new BusinessSettings("Other")));
        Assert.Throws<StoreError>(()=>shop.SaveProduct(owner,Product with {Stock=1,Serialized=false}));
        Assert.Throws<StoreError>(()=>shop.SaveProducts(owner,[Product with {Stock=0}]));
        Assert.Throws<StoreError>(()=>shop.CompleteStocktake(owner,[new(id,Product.Revision,3)]));
        Assert.Throws<StoreError>(()=>Change("add","a-03","a-01"));
        Assert.Throws<StoreError>(()=>Change("remove","a-01","no"));
        Assert.Equal(2,shop.Serials(owner,id).Count);
        var old=Product;
        Change("add","a-03");
        Assert.Throws<StoreError>(()=>shop.ChangeSerials(owner,new(id,old.Revision,"remove",["a-01"])));
        Change("remove","a-03");
        var sale=shop.Pay(owner,Pay("a-01"));
        Change("disable");
        shop.SetBusinessSettings(owner,shop.GetBusinessSettings() with {SerialTracking=false});
        Assert.False(Product.Serialized);
        Assert.Equal(1,Product.Stock);
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Refund(sale,"a-02")));
        shop.Pay(owner,Refund(sale,"a-01"));
        Assert.Equal(2,Product.Stock);
        Assert.Empty(shop.Serials(owner,id));
        Assert.Equal("A-01",Assert.Single(shop.Details(owner,sale.Id).Items!.Single().Serials!));
        shop.Backup(owner);
    }

    [Fact]
    public void SerializedSalesAndReturnsAreAtomicAndBoundToTheOriginalReceipt()
    {
        Enable();
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Pay("a-01"," A-01 ")));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Pay("a-01","missing")));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,new(Guid.NewGuid(),[new(id,1,1000)],1000)));
        Assert.Empty(shop.History(owner));
        Assert.Equal(2,Product.Stock);
        var request=Pay("a-01","A-02");
        var sale=shop.Pay(owner,request);
        Assert.Equal(sale.Number,shop.Pay(owner,request).Number);
        Assert.Equal(0,Product.Stock);
        shop.Pay(owner,Refund(sale,"a-02"));
        Assert.Equal("A-01",Assert.Single(shop.Details(owner,sale.Id).Items!.Single().ReturnableSerials!));
        var more=shop.Pay(owner,Pay("A-02"));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Refund(sale,"a-02")));
        shop.Pay(owner,Refund(more,"A-02"));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,Pay("A-01")));
        Assert.Equal(1,Product.Stock);
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(root,"copy"));
        Assert.Equal(2,restored.Serials(owner,id).Count);
        Assert.Equal(1,restored.Catalog(owner).Single().Stock);
    }

    [Fact]
    public void ReceivingRequiresEverySerialAndRollsBackSupplierDebt()
    {
        Enable();
        var supplier=shop.SaveSupplier(owner,new(null,"Vendor",""));
        shop.OrderStock(owner,new(Guid.NewGuid(),supplier,[new(id,2,600)]));
        var order=shop.Orders(owner).Single();
        Assert.Throws<StoreError>(()=>shop.FinishOrder(owner,order.Id,true));
        Assert.Throws<StoreError>(()=>shop.FinishOrder(owner,order.Id,true,new(new(){{id,["x","a-01"]}})));
        Assert.Equal(2,Product.Stock);
        Assert.Equal("Pending",shop.Orders(owner).Single().State);
        Assert.Equal(0,shop.Dashboard(owner).Payables);
        shop.FinishOrder(owner,order.Id,true,new(new(){{id,["x","y"]}}));
        Assert.Equal(1200,shop.Dashboard(owner).Payables);
        Assert.Equal(4,Product.Stock);
        Assert.Equal(4,shop.Serials(owner,id).Count);
    }

    [Fact]
    public void OldSalesRemainReturnableAfterEnrollment()
    {
        var sale=shop.Pay(owner,new(Guid.NewGuid(),[new(id,1,1000)],1000));
        shop.SetBusinessSettings(owner,new BusinessSettings("Shop",SerialTracking:true));
        Assert.Throws<StoreError>(()=>Change("enable","a","b"));
        Change("enable","a");
        shop.Pay(owner,Refund(sale,"b"));
        Assert.Equal(2,shop.Serials(owner,id).Count);
        shop.Backup(owner);
    }

    [Fact]
    public void InvoiceReprintPreservesOriginalSaleAndCustomer()
    {
        Enable();
        var buyer=shop.SaveCustomer(owner,new(null,"Customer",""));
        var sale=shop.Pay(owner,Pay("a-02") with {Customer=buyer,Credit=750,Cash=250});
        var input=new InvoiceRequest(sale.Id,"Ignored","2099-01-01","Warranty");
        var invoice=shop.IssueInvoice(owner,input);
        Assert.Equal(invoice.Header,shop.IssueInvoice(owner,input).Header);
        Assert.Throws<StoreError>(()=>shop.IssueInvoice(owner,input with {Note="Another"}));
        Assert.Single(shop.History(owner));
        Assert.Equal(1,Product.Stock);
        Assert.Equal(750,shop.Dashboard(owner).Receivables);
        shop.SaveCustomer(owner,new(buyer,"Changed",""));
        var refund=shop.Pay(owner,Refund(sale,"a-02"));
        Assert.Throws<StoreError>(()=>shop.IssueInvoice(owner,input with {Receipt=refund.Id}));
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(root,"copy"));
        var header=restored.Invoices(owner,invoice.Header.Number).Single();
        Assert.Equal("Customer",header.Buyer);
        Assert.Equal("A-02",restored.GetInvoice(owner,sale.Id)!.Sale.Items!.Single().Serials!.Single());
    }

    [Fact]
    public void DashboardAndReportsUseNetAmountsAndAllowListedMetrics()
    {
        Enable();
        var sale=shop.Pay(owner,Pay("a-01","a-02") with {Cash=1300,Card=500,Discount=200});
        shop.Pay(owner,Refund(sale,"a-02"));
        shop.Spend(owner,new(Guid.NewGuid(),"Fee",100,false));
        var dashboard=shop.Dashboard(owner);
        Assert.Equal(7,dashboard.Week.Count);
        Assert.Equal(200,dashboard.Today.AfterExpenses);
        Assert.Equal(1,dashboard.LowStock);
        var date=dashboard.Today.Day;
        ReportRequest input=new(date,date,["Net sales","Gross profit","After expenses","Sales"]);
        var table=shop.CustomReport(owner,input);
        Assert.Equal(new long[]{900,300,200,1},table.Totals);
        Assert.Equal(table.Totals,table.Rows.Single().Values);
        Assert.True(Workbook.Export(table).AsSpan().StartsWith("PK"u8));
        Assert.Throws<StoreError>(()=>shop.CustomReport(owner,input with {Columns=["Unknown"]}));
        Assert.Throws<StoreError>(()=>shop.CustomReport(owner,input with {Columns=["Sales","Sales"]}));
        Assert.Throws<StoreError>(()=>shop.CustomReport(owner,input with {From="2099-01-01"}));
        Assert.Throws<StoreError>(()=>shop.CustomReport(owner,input with {From="2026-02-30"}));
    }

    [Fact]
    public void CashierCannotAccessManagementOrModifySerialInventory()
    {
        Enable();
        var cashier=shop.AddCashier(owner,new("Staff","temporary-login")).Id;
        var sale=shop.Pay(cashier,Pay("a-01"));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.ChangeSerials(cashier,new(id,Product.Revision,"disable",[])));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Serials(cashier,id));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Dashboard(cashier));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.CustomReport(cashier,new("2026-01-01","2026-12-31",["Sales"])));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.IssueInvoice(cashier,new(sale.Id,"Buyer")));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.GetInvoice(cashier,sale.Id));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Invoices(cashier));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Pay(cashier,Refund(sale,"a-01")));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SetBusinessSettings(cashier,new("Other")));
    }

    [Fact]
    public void CorruptSerialSnapshotIsRefused()
    {
        Enable();
        var path=shop.Backup(owner);
        using(var db=new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="DELETE FROM serial_unit";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<StoreError>(()=>Shop.Restore(path,Path.Combine(root,"invalid")));
    }

    [Fact]
    public void BadRepaymentSnapshotIsRefused()
    {
        var buyer=shop.SaveCustomer(owner,new(null,"Buyer",""));
        shop.Pay(owner,new(Guid.NewGuid(),[new(id,1,1000)],0,Customer:buyer,Credit:1000));
        shop.RepayCustomer(owner,buyer,Guid.NewGuid(),150,50);
        var path=shop.Backup(owner);
        using(var db=new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE customer_ledger SET cash=0 WHERE shift_id IS NOT NULL";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<StoreError>(()=>Shop.Restore(path,Path.Combine(root,"bad-credit")));
    }

    [Fact]
    public void VersionEightUpgradeRetainsExistingStockAndReceipts()
    {
        var legacy=Directory.CreateDirectory(Path.Combine(root,"v8")).FullName;
        using(var db=new SqliteConnection($"Data Source={legacy}/market.db;Pooling=False"))
        {
            db.Open();
            using var cmd=db.CreateCommand();
            foreach(var name in new[]{"Schema","Upgrade","ExpandLimits","Operations","Credit","ReceiptSettings","Business","BusinessCustomization"})
            {
                using var script=new StreamReader(typeof(Shop).Assembly.GetManifestResourceStream($"Market.Core.{name}.sql")!);
                cmd.CommandText=script.ReadToEnd();
                cmd.ExecuteNonQuery();
            }
            cmd.CommandText="""
                INSERT INTO store VALUES(1,'branch','Prior store');
                INSERT INTO employee(id,name,hash,manager) VALUES('owner','Owner','fake',1);
                INSERT INTO business_settings VALUES(1,'Test',1,1,1,1,1,1,1,1,1);
                INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum) VALUES('p','1','Unit','Products',1,5,3,0);
                INSERT INTO movement VALUES('m','p','owner',NULL,'2026-01-01',4,'Opening');
                INSERT INTO receipt(id,branch,employee,occurred,day,total,cash,request)
                  VALUES('s','branch','owner','2026-01-02','2026-01-02',5,5,'{}');
                INSERT INTO line(receipt,product,name,barcode,quantity,price,cost,net,basis) VALUES('s','p','Unit','1',1,5,1,5,1);
                INSERT INTO movement VALUES('n','p','owner','s','2026-01-02',-1,'Sale');
                """;
            cmd.ExecuteNonQuery();
        }
        var migrated=new Shop(legacy);
        Assert.Equal(3,migrated.Catalog("owner").Single().Stock);
        Assert.False(migrated.GetBusinessSettings().SerialTracking);
        Assert.Equal(5,migrated.Details("owner","s").Total);
        Assert.Single(Directory.GetFiles(Path.Combine(legacy,"backups"),"before-upgrade-*.db"));
    }

    [Fact]
    public void DesktopBridgeCoversNewFeatures()
    {
        var desktop=new DesktopSession(shop);
        static JsonElement Input(object o)=>JsonSerializer.SerializeToElement(o);
        desktop.Handle("login",Input(new Login("Owner","initial-password")));
        desktop.Handle("business-settings",Input(new BusinessSettings("Company",SerialTracking:true)));
        desktop.Handle("serials",Input(new SerialChange(id,Product.Revision,"enable",["A","B"])));
        Assert.Equal(2,Assert.IsType<List<SerialUnit>>(desktop.Handle("serials/"+id)).Count);
        var receipt=Assert.IsType<Receipt>(desktop.Handle("pay",Input(Pay("b"))));
        var report=Assert.IsType<DashboardData>(desktop.Handle("dashboard"));
        var request=new ReportRequest(report.Today.Day,report.Today.Day,["Sales"]);
        Assert.True(desktop.CustomExcel(request).Length>0);
        Assert.Equal(1,Assert.IsType<ReportTable>(desktop.Handle("custom-report",Input(request))).Totals.Single());
        var invoice=Assert.IsType<Invoice>(desktop.Handle("invoices",Input(new InvoiceRequest(receipt.Id,"Customer"))));
        Assert.Equal(invoice.Header,Assert.IsType<List<InvoiceHeader>>(desktop.Handle("invoices")).Single());
    }
}
