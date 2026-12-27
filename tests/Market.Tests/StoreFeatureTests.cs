using Market.Core;
using Market.Desktop;
using System.Text.Json;
using Xunit;

namespace Market.Tests;

public sealed class StoreFeatureTests : IDisposable
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now=new(2026,1,31,12,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
        public override TimeZoneInfo LocalTimeZone=>TimeZoneInfo.Utc;
    }
    readonly Clock clock=new();
    readonly string root=Directory.CreateTempSubdirectory("narin-options-").FullName;
    readonly Shop shop;
    readonly string owner,product;
    Product Item=>shop.Catalog(owner).Single(p=>p.Id==product);
    BusinessSettings Settings=>shop.GetBusinessSettings();

    public StoreFeatureTests()
    {
        shop=new Shop(root,clock);
        owner=shop.Initialize(new("Shop","Owner","test-password",false)).Id;
        product=shop.SaveProduct(owner,new(null,"001","Phone","Tech",100,200,4,0,null));
    }
    public void Dispose()=>Directory.Delete(root,true);
    Receipt Sale(int count=1,string? customer=null)=>shop.Pay(owner,new(Guid.NewGuid(),[new(product,count,200)],
        customer==null?200*count:0,Customer:customer,Credit:customer==null?0:200*count));

    [Fact]
    public void DisabledFeaturesAndStaffRolesAreEnforcedInCore()
    {
        Assert.False(Settings.WarrantyTracking);
        Assert.False(Settings.ProductVariants);
        Assert.Throws<StoreError>(()=>shop.Warranties(owner));
        Assert.Throws<StoreError>(()=>shop.SaveWarranty(owner,new(product,6)));
        Assert.Throws<StoreError>(()=>shop.SaveVariant(owner,new("Phone","Red",product)));
        var user=shop.AddCashier(owner,new("Staff","test-password")).Id;
        shop.SetBusinessSettings(owner,Settings with {ProductVariants=true,WarrantyTracking=true});
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveVariant(user,new("Phone","Red",product)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.UnlinkVariant(user,product));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Warranties(user));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveWarranty(user,new(product,6)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.DebtReminders(user));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SetReminder(user,new("x",null)));
        shop.SetBusinessSettings(owner,Settings with {Customers=false});
        Assert.Throws<StoreError>(()=>shop.DebtReminders(owner));
        shop.SetBusinessSettings(owner,Settings with {Customers=true,DebtReminders=false});
        Assert.Throws<StoreError>(()=>shop.DebtReminders(owner));
    }

    [Fact]
    public void VariantsKeepIndependentStockAndHistoricalNames()
    {
        shop.SetBusinessSettings(owner,Settings with {ProductVariants=true});
        shop.SaveVariant(owner,new("Model","Blue",product));
        var red=shop.SaveVariant(owner,new("Model","Red",Barcode:"002",Category:"Tech",Cost:150,Price:250,Stock:3));
        Assert.Throws<StoreError>(()=>shop.SaveVariant(owner,new("model","RED",Barcode:"003",Category:"Tech",Price:200)));
        Assert.Equal(2,shop.Catalog(owner).Count);
        var sale=Sale();
        Assert.Equal("Phone · Blue",sale.Items!.Single().Name);
        Assert.Equal(3,Item.Stock);
        Assert.Equal(3,shop.Catalog(owner).Single(x=>x.Id==red).Stock);
        shop.Pay(owner,new(Guid.NewGuid(),[new(red,2,250)],500));
        Assert.Equal(1,shop.Catalog(owner).Single(x=>x.Id==red).Stock);
        shop.SaveVariant(owner,new("Model","Green",red));
        Assert.Equal("Model · Green",shop.Catalog(owner).Single(x=>x.Id==red).DisplayName);
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(root,"variants"));
        Assert.Equal("Green",restored.Catalog(owner).Single(x=>x.Id==red).Choice);
        shop.SetBusinessSettings(owner,Settings with {ProductVariants=false});
        Assert.Null(Item.Family);
        Assert.Throws<StoreError>(()=>shop.UnlinkVariant(owner,product));
        shop.SetBusinessSettings(owner,Settings with {ProductVariants=true});
        Assert.Equal("Blue",Item.Choice);
        shop.UnlinkVariant(owner,product);
        Assert.Null(Item.Family);
        Assert.Equal(3,Item.Stock);
        Assert.Equal("Phone · Blue",shop.Details(owner,sale.Id).Items!.Single().Name);
    }

    [Fact]
    public void CoverageIsIssuedOnceAndReturnsFollowIndividualSerials()
    {
        shop.SetBusinessSettings(owner,Settings with {WarrantyTracking=true,SerialTracking=true});
        shop.ChangeSerials(owner,new(product,Item.Revision,"enable",["A","B","C","D"]));
        shop.SaveWarranty(owner,new(product,1));
        var request=new Payment(Guid.NewGuid(),[new(product,2,200,["A","B"])],400);
        var sale=shop.Pay(owner,request);
        Assert.Equal("2026-02-28",sale.Items!.Single().WarrantyUntil);
        shop.Pay(owner,request);
        Assert.Equal(2,shop.Warranties(owner).Count);
        shop.SaveWarranty(owner,new(product,12));
        shop.Pay(owner,new(Guid.NewGuid(),[new(product,1,200,["B"])],0,sale.Id));
        shop.Pay(owner,new(Guid.NewGuid(),[new(product,1,200,["B"])],200));
        var list=shop.Warranties(owner);
        Assert.Equal("Returned",list.Single(x=>x.Serial=="B"&&x.Receipt==sale.Id).Status);
        Assert.Equal("Active",list.Single(x=>x.Receipt!=sale.Id).Status);
        Assert.Equal("Expiring soon",list.Single(x=>x.Serial=="A").Status);
        clock.Now=clock.Now.AddMonths(2);
        Assert.Equal("Expired",shop.Warranties(owner).Single(x=>x.Serial=="A").Status);
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(root,"copy"));
        Assert.Equal(3,restored.Warranties(owner).Count);
        Assert.Equal(12,restored.Catalog(owner).Single().WarrantyMonths);
    }

    [Fact]
    public void PriorSalesAndPartialReturnsUseOriginalSaleDate()
    {
        var original=Sale(2);
        shop.SetBusinessSettings(owner,Settings with {WarrantyTracking=true});
        shop.SaveWarranty(owner,new(product,6,original.Id));
        Assert.Throws<StoreError>(()=>shop.SaveWarranty(owner,new(product,10,original.Id)));
        Assert.Throws<StoreError>(()=>shop.SaveWarranty(owner,new(product,121)));
        var refund=shop.Pay(owner,new(Guid.NewGuid(),[new(product,1,200)],0,original.Id));
        Assert.Throws<StoreError>(()=>shop.SaveWarranty(owner,new(product,6,refund.Id)));
        Assert.Equal(1,shop.Warranties(owner).Single().Quantity);
        shop.SaveWarranty(owner,new(product,12));
        shop.SetBusinessSettings(owner,Settings with {WarrantyTracking=false});
        Assert.Null(Sale().Items!.Single().WarrantyUntil);
        shop.SetBusinessSettings(owner,Settings with {WarrantyTracking=true});
        Assert.Equal("2026-07-31",shop.Warranties(owner).Single().Expires);
        shop.SaveWarranty(owner,new(product,0));
        Assert.Null(Sale().Items!.Single().WarrantyUntil);
    }

    [Fact]
    public void DebtDatesUseInvoiceOrDefaultAndNeverAlterAccountEntries()
    {
        var customer=shop.SaveCustomer(owner,new(null,"Buyer","555"));
        var first=Sale(2,customer);
        var second=Sale(1,customer);
        Assert.Equal("2026-03-02",shop.DebtReminders(owner).First().Due);
        shop.IssueInvoice(owner,new(first.Id,"Buyer","2026-02-01"));
        var row=shop.DebtReminders(owner).First();
        Assert.Equal("Invoice",row.Source);
        Assert.Equal("2026-02-01",row.Due);
        Assert.Throws<StoreError>(()=>shop.SetReminder(owner,new(first.Id,"2026-01-30")));
        shop.SetReminder(owner,new(first.Id,"2026-01-31"));
        Assert.Equal("Due today",shop.DebtReminders(owner).First().Status);
        Assert.Equal(2,shop.CustomerLedger(owner,customer).Count);
        shop.RepayCustomer(owner,customer,Guid.NewGuid(),100,0);
        Assert.Equal(300,shop.DebtReminders(owner).First().Outstanding);
        shop.Pay(owner,new(Guid.NewGuid(),[new(product,1,200)],0,second.Id));
        Assert.Equal(300,shop.DebtReminders(owner).Single().Outstanding);
        var restored=Shop.Restore(shop.Backup(owner),Path.Combine(root,"reminders"));
        Assert.Equal("2026-01-31",restored.DebtReminders(owner).Single().Due);
        clock.Now=clock.Now.AddDays(1);
        Assert.Equal("Overdue",shop.DebtReminders(owner).Single().Status);
        shop.SetReminder(owner,new(first.Id,null));
        Assert.Equal("Due today",shop.DebtReminders(owner).Single().Status);
        shop.CloseShift(owner,new(shop.Shifts(owner).Single().Id,100));
        shop.RepayCustomer(owner,customer,Guid.NewGuid(),0,300);
        Assert.Empty(shop.DebtReminders(owner));
        Assert.Throws<StoreError>(()=>shop.SetReminder(owner,new(first.Id,null)));
    }

    [Fact]
    public void DesktopActionsUseSameFeatureFlagsAndCatalog()
    {
        var app=new DesktopSession(shop,clock);
        static JsonElement Data(object value)=>JsonSerializer.SerializeToElement(value);
        app.Handle("login",Data(new Login("Owner","test-password")));
        app.Handle("business-settings",Data(Settings with {WarrantyTracking=true,ProductVariants=true}));
        app.Handle("variants",Data(new VariantInput("Test","Small",product)));
        app.Handle("warranties",Data(new WarrantyInput(product,3)));
        var sale=Sale();
        Assert.Equal("Small",Item.Choice);
        Assert.Equal(sale.Id,Assert.IsType<List<WarrantyRow>>(app.Handle("warranties")).Single().Receipt);
        Assert.Empty(Assert.IsType<List<DebtReminder>>(app.Handle("debt-reminders")));
        app.Handle("variants/"+product+"/unlink",Data(new {}));
        Assert.Null(Item.Family);
    }
}
