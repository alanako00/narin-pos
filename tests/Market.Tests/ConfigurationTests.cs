using System.Security.Cryptography;
using System.Text.Json;
using Market.Core;
using Market.Core.Infrastructure;
using Market.Desktop;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class ConfigurationTests : IDisposable
{
    sealed class Clock : TimeProvider
    {
        public int Days;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026,12,23,12,0,0,TimeSpan.Zero).AddDays(Days);
    }

    readonly Clock clock = new();
    readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    readonly string root = Directory.CreateTempSubdirectory("narin-plan-").FullName;
    readonly Shop shop;
    readonly string owner, product;
    readonly Installation identity;
    Item[] Items => [new(product,1,1000)];

    Shop Open(string dir)
    {
        var publicKey = key.ExportParameters(false);
        return new(new StoreDatabase(dir,clock,new ConfigurationReader(doc => OfflineConfiguration.Verify(doc, publicKey))));
    }

    public ConfigurationTests()
    {
        shop = Open(root);
        owner = shop.Initialize(new("Test","Owner","test-only-pass",false)).Id;
        identity = shop.Configuration(owner).Identity;
        product = shop.SaveProduct(owner,new(null,"001","Test","General",400,1000,5,0,null));
    }

    public void Dispose()
    {
        key.Dispose();
        Directory.Delete(root,true);
    }

    CustomerPlan Plan(string preset = "custom", long revision = 1) =>
        new(FeatureRegistry.Schema,identity,revision,preset,FeatureRegistry.Packages.Single(x=>x.Id==preset).Features,new());

    string Sign(CustomerPlan plan)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(plan,OfflineConfiguration.Json);
        var signature = key.SignData(payload,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new SignedConfiguration(payload,signature),OfflineConfiguration.Json);
    }

    void Apply(CustomerPlan plan) => shop.ImportConfiguration(owner,Sign(plan));

    [Theory]
    [InlineData("supermarket")]
    [InlineData("grocery")]
    [InlineData("mobile")]
    [InlineData("electronics")]
    [InlineData("clothing")]
    [InlineData("jewelry")]
    [InlineData("furniture")]
    [InlineData("retail")]
    [InlineData("custom")]
    public void EachPresetSupportsCoreSalesAndOfflineReopen(string preset)
    {
        var plan = Plan(preset);
        Apply(plan);
        var reopened = Open(root);
        var access = reopened.AccessFor(owner);
        Assert.Equal(1,access.Revision);
        Assert.Equal(preset,access.Package);
        Assert.All(FeatureRegistry.Core,feature=>Assert.Contains(feature,plan.Features));
        foreach (var feature in new[]{"customers","reports","invoices","serialTracking","purchasing","customReports","cashDrawer"})
            Assert.Equal(plan.Features.Contains(feature),access.Can(feature));
        var sale = reopened.Pay(owner,new(Guid.NewGuid(),Items,1200));
        Assert.Equal(200,sale.Change);
        Assert.Equal(4,Assert.Single(reopened.Catalog(owner)).Stock);
        Assert.True(File.Exists(reopened.Backup(owner)));
    }

    [Fact]
    public void InvalidSignedInputsLeaveLastValidAuthorizationIntact()
    {
        Apply(Plan());
        var next = Plan("mobile",2);
        string document = Sign(next);
        var envelope = JsonSerializer.Deserialize<SignedConfiguration>(document,OfflineConfiguration.Json)!;
        envelope.Payload[0] ^= 1;
        Assert.Throws<StoreError>(()=>OfflineConfiguration.Verify(document));
        foreach (var bad in new[]{null!, "", "{}", new string(' ',33000), document[..^1],
            JsonSerializer.Serialize(envelope,OfflineConfiguration.Json),document.Insert(1,"\"payload\":\"\","),
            document.Insert(1,"\"unknown\":1,"),Sign(Plan("mobile")),Sign(next with {Schema=2}),
            Sign(next with {Identity=identity with {Customer=Guid.NewGuid().ToString("N")}}),
            Sign(next with {Identity=identity with {Store="elsewhere"}}),
            Sign(next with {Identity=identity with {InstallationId=Guid.NewGuid().ToString("N")}})})
            Assert.Throws<StoreError>(()=>shop.ImportConfiguration(owner,bad));
        Assert.Equal(1,Assert.Single(Open(root).Configuration(owner).History).Revision);
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Invoices(owner));
    }

    [Fact]
    public void ValidateCoreDependenciesConflictsAndUnsupportedRules()
    {
        var plan = Plan();
        foreach (var id in FeatureRegistry.Core)
            Assert.Throws<StoreError>(()=>Apply(plan with {Features=plan.Features.Except([id]).ToArray()}));
        foreach (string[] extras in new string[][] {["unknown"],["checkout"],["customReports"],["debtReminders"],["receiptsOnly","invoices"]})
            Assert.Throws<StoreError>(()=>Apply(plan with {Features=[..plan.Features,..extras]}));
        foreach (var rules in new BusinessRules[]{new(CashierDiscountPercent:101), new(ReturnDays:-1),
            new(CreditLimit:500),new(ExpiryWarningDays:366),new(BlockNegativeStock:false),new(BlockExpiredSales:false),
            new(DefaultWarrantyMonths:12),new(Currency:"USD")})
            Assert.Throws<StoreError>(()=>Apply(plan with {Rules=rules}));
        Assert.Empty(shop.Configuration(owner).History);
    }

    [Fact]
    public void RollbackMustBeResignedAndMatchPreviousContent()
    {
        var first = Plan("mobile");
        Apply(first);
        Apply(Plan("custom",2));
        Assert.Throws<StoreError>(()=>Apply(first));
        Assert.Throws<StoreError>(()=>Apply(Plan("retail",3) with {RollbackOf=1}));
        Assert.Throws<StoreError>(()=>Apply(first with {Revision=3,RollbackOf=1,Rules=new(ReturnDays:10)}));
        Apply(first with {Revision=3,RollbackOf=1});
        var current = Open(root).Configuration(owner);
        Assert.Equal(new long[]{3,2,1},current.History.Select(x=>x.Revision));
        Assert.Equal(1,current.History[0].RollbackOf);
        Assert.Equal(first.Features,current.Authorized);
        Assert.Contains(shop.Log(owner),x=>x.Action=="Configuration rollback");
    }

    [Fact]
    public void StoreIdentitiesAndRolesAreIndependent()
    {
        var other = Open(Path.Combine(root,"other"));
        var user = other.Initialize(new("Other","Owner","test-only-pass",false)).Id;
        var second = other.Configuration(user);
        Assert.NotEqual(identity.Customer,second.Identity.Customer);
        Assert.NotEqual(identity.Store,second.Identity.Store);
        Assert.NotEqual(identity.InstallationId,second.Identity.InstallationId);
        Apply(Plan("grocery"));
        Assert.Throws<StoreError>(()=>other.ImportConfiguration(user,Sign(Plan("mobile"))));
        other.ImportConfiguration(user,Sign(Plan("mobile") with {Identity=second.Identity}));
        Assert.True(other.AccessFor(user).Can("serialTracking"));
        Assert.False(shop.AccessFor(owner).Can("serialTracking"));
        Assert.Throws<UnauthorizedAccessException>(()=>other.Configuration(owner));
        Assert.Empty(other.Catalog(user));
    }

    [Fact]
    public void CustomRoleRevokesSessionsAndCannotElevateOrOverridePlan()
    {
        var manager = shop.AddStaff(owner,new("Supervisor","test-only-pass",true));
        var cashier = shop.AddCashier(owner,new("Clerk","test-only-pass"));
        Assert.Equal("Owner",shop.AccessFor(owner).Role);
        Assert.Equal("Manager",shop.AccessFor(manager.Id).Role);
        Assert.Equal("Cashier",shop.AccessFor(cashier.Id).Role);
        var login = new Login(manager.Name,"test-only-pass");
        var desktop = new DesktopSession(shop,clock);
        desktop.Handle("login",JsonSerializer.SerializeToElement(login,JsonSerializerOptions.Web));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveRole(manager.Id,new("Admin",["reports"])));
        Assert.Throws<StoreError>(()=>shop.SaveRole(owner,new("Owner",[])));
        Assert.Throws<StoreError>(()=>shop.SaveRole(owner,new("Bad",["customReports"])));
        Assert.Throws<StoreError>(()=>shop.SaveRole(owner,new("Bad",["roles"])));
        shop.SaveRole(owner,new("Analyst",["reports"]));
        Assert.Throws<StoreError>(()=>shop.AssignRole(owner,new(owner,"Analyst")));
        shop.AssignRole(owner,new(manager.Id,"Analyst"));
        Assert.Throws<SessionExpiredException>(()=>desktop.RequireUser());
        Assert.False(shop.SignIn(login).Manager);
        Assert.True(shop.AccessFor(manager.Id).Can("reports"));
        Assert.Null(Assert.Single(shop.Catalog(manager.Id)).Cost);
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Pay(manager.Id,new(Guid.NewGuid(),Items,1000)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.AssignRole(manager.Id,new(manager.Id,null)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.ImportConfiguration(manager.Id,Sign(Plan())));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Configuration(cashier.Id));
        Apply(Plan());
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Report(manager.Id,"2026"));
        var previous = shop.Me(manager.Id);
        shop.SaveRole(owner,new("Analyst",["checkout"]));
        Assert.NotEqual(previous.Epoch,shop.Me(manager.Id).Epoch);
        shop.AssignRole(owner,new(manager.Id,null));
        Assert.True(shop.SignIn(login).Manager);
        Assert.Contains(shop.Log(owner),x=>x.Action=="Role assignment");
        Assert.Contains(shop.Log(owner),x=>x.Action=="Role permissions");
    }

    [Fact]
    public void RestrictedFeaturesBlockNewObligationsAndAllowExistingSettlements()
    {
        var buyer = shop.SaveCustomer(owner,new(null,"Buyer",""));
        var other = shop.SaveCustomer(owner,new(null,"Other",""));
        var supplier = shop.SaveSupplier(owner,new(null,"Parts",""));
        var unrelated = shop.SaveSupplier(owner,new(null,"Other",""));
        var sale = shop.Pay(owner,new(Guid.NewGuid(),Items,300,Customer:buyer,Credit:700));
        shop.OrderStock(owner,new(Guid.NewGuid(),supplier,[new(product,2,400)]));
        var order = Assert.Single(shop.Orders(owner)).Id;
        var held = shop.HoldSale(owner,null,"Open",Items);
        Apply(Plan());
        var access = shop.AccessFor(owner);
        Assert.True(access.Can("collect") && access.Can("resume") && access.Can("settleOrders"));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveCustomer(owner,new(null,"New","")));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Pay(owner,new(Guid.NewGuid(),Items,0,Customer:buyer,Credit:1000)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.HoldSale(owner,null,"New",Items));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SupplierAdjustment(owner,supplier,200,"New"));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.CustomerLedger(owner,other));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SupplierLedger(owner,unrelated));
        Assert.Equal(buyer,Assert.Single(shop.Customers(owner)).Id);
        shop.RepayCustomer(owner,buyer,Guid.NewGuid(),500,200);
        shop.FinishOrder(owner,order,true);
        Assert.Equal(supplier,Assert.Single(shop.Suppliers(owner)).Id);
        Assert.Equal(800,Assert.Single(shop.SupplierBalances(owner)).Balance);
        shop.SupplierAdjustment(owner,supplier,-800,"Paid");
        shop.Pay(owner,new(Guid.NewGuid(),Items,1000,Held:held));
        Assert.DoesNotContain(shop.AccessFor(owner).Actions,x=>x is "collect" or "resume" or "settleOrders");
        Assert.Equal(5,Assert.Single(shop.Catalog(owner)).Stock);
        Assert.Equal(700,shop.Details(owner,sale.Id).Credit);
        Apply(Plan("mobile",2));
        Assert.Equal(2,shop.CustomerLedger(owner,buyer).Count);
        Assert.Equal(0,shop.SupplierLedger(owner,supplier).Sum(x=>x.Amount));
        Assert.Empty(shop.HeldSales(owner));
    }

    [Fact]
    public void RulesApplyAtQuoteAndPostingAndRespectFinancialLimits()
    {
        var staff = shop.AddCashier(owner,new("Clerk","test-only-pass")).Id;
        var manager = shop.AddStaff(owner,new("Supervisor","test-only-pass",true)).Id;
        var buyer = shop.SaveCustomer(owner,new(null,"Buyer",""));
        Apply(Plan("mobile") with {Rules=new(10,true,1,CreditLimit:600,DefaultWarrantyMonths:6,PrintAfterPayment:true,OpenCashDrawer:false)});
        Assert.False(shop.AccessFor(owner).Can("cashDrawer"));
        Assert.True(shop.AccessFor(owner).Rules.PrintAfterPayment);
        Assert.Throws<StoreError>(()=>shop.Quote(staff,Items,1,10,false));
        Assert.Throws<StoreError>(()=>shop.Pay(staff,new(Guid.NewGuid(),Items,1000,Discount:101)));
        Assert.Equal(900,shop.Quote(staff,Items,0,10,false).Total);
        var sale = shop.Pay(staff,new(Guid.NewGuid(),Items,300,Percent:10,Customer:buyer,Credit:600));
        Assert.Equal("2027-06-23",Assert.Single(sale.Items!).WarrantyUntil);
        Assert.Throws<StoreError>(()=>shop.Pay(staff,new(Guid.NewGuid(),Items,999,Customer:buyer,Credit:1)));
        Assert.Equal(4,Assert.Single(shop.Catalog(owner)).Stock);
        Assert.Equal(600,Assert.Single(shop.Customers(owner)).Balance);
        Assert.Throws<UnauthorizedAccessException>(()=>shop.PreviewRefund(manager,new(sale.Id,Items)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Pay(manager,new(Guid.NewGuid(),Items,0,Original:sale.Id)));
        clock.Days = 1;
        Assert.Equal(600,shop.PreviewRefund(owner,new(sale.Id,Items)).Credit);
        clock.Days = 2;
        Assert.Throws<StoreError>(()=>shop.PreviewRefund(owner,new(sale.Id,Items)));
        Assert.Throws<StoreError>(()=>shop.Pay(owner,new(Guid.NewGuid(),Items,0,Original:sale.Id)));
        Assert.Single(shop.History(owner));
    }

    [Fact]
    public void LocalSwitchesAndBatchEndpointsCannotBypassSignedGrants()
    {
        var plan = Plan();
        Apply(plan);
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SetBusinessSettings(owner,shop.GetBusinessSettings() with {SerialTracking=true}));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Dashboard(owner));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveVariant(owner,new("Test","Blue",product)));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.ProductImage(owner,product));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Stocktakes(owner));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Serials(owner,product));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.Warranties(owner));
        var item = Assert.Single(shop.Catalog(owner));
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveProducts(owner,[item]));
        Apply(plan with {Revision=2,Features=[..plan.Features,"bulkPrices","expiryAlerts"],Rules=new(ExpiryWarningDays:2)});
        Assert.Throws<UnauthorizedAccessException>(()=>shop.SaveProducts(owner,[item with {Stock=0}]));
        shop.SaveProducts(owner,[item with {Price=1500}]);
        Assert.Equal(1500,Assert.Single(shop.Catalog(owner)).Price);
        shop.SaveProduct(owner,new(null,"002","Milk","Food",100,200,1,0,null,Expiry:"2026-12-26"));
        Assert.Equal(new ExpirySummary(0,0),shop.ExpiryCounts(owner));
        clock.Days++;
        Assert.Equal(new ExpirySummary(0,1),shop.ExpiryCounts(owner));
    }

    [Fact]
    public void FailedAuditRollsBackSwitchesAndRevisionTogether()
    {
        using var db = new SqliteConnection($"Data Source={Path.Combine(root,"market.db")};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER abort_import BEFORE INSERT ON audit WHEN NEW.action='Configuration applied' BEGIN SELECT RAISE(ABORT,'test'); END;";
        cmd.ExecuteNonQuery();
        var previous = shop.GetBusinessSettings();
        Assert.Throws<SqliteException>(()=>Apply(Plan()));
        Assert.Equal(previous,shop.GetBusinessSettings());
        Assert.Empty(Open(root).Configuration(owner).History);
    }

    [Fact]
    public void VersionTenUpgradePreservesOriginalRolesAndCreatesRestorableSnapshot()
    {
        var path = Directory.CreateDirectory(Path.Combine(root,"v10")).FullName;
        var file = Path.Combine(path,"market.db");
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            foreach (var name in new[]{"Schema","Upgrade","ExpandLimits","Operations","Credit","ReceiptSettings",
                                      "Business","BusinessCustomization","Tracking","StoreFeatures"})
            {
                using var script = new StreamReader(typeof(Shop).Assembly.GetManifestResourceStream($"Market.Core.{name}.sql")!);
                cmd.CommandText = script.ReadToEnd();
                cmd.ExecuteNonQuery();
            }
            cmd.CommandText = """
                INSERT INTO store VALUES(1,'prior','My shop');
                INSERT INTO employee(id,name,hash,manager,supervisor) VALUES
                    ('o','Owner','unused',1,0),('m','Manager','unused',0,1),('c','Clerk','unused',0,0);
                """;
            cmd.ExecuteNonQuery();
        }
        var migrated = new Shop(path);
        Assert.True(migrated.Me("o").Owner);
        Assert.Equal("Manager",migrated.AccessFor("m").Role);
        Assert.True(migrated.AccessFor("m").Can("reports"));
        Assert.Equal("Cashier",migrated.AccessFor("c").Role);
        Assert.False(migrated.AccessFor("c").Can("reports"));
        Assert.True(migrated.AccessFor("c").Can("checkout"));
        Assert.Equal("prior",migrated.Configuration("o").Identity.Store);
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(path,"backups"),"before-configuration-*.db"));
        using (var db = new SqliteConnection($"Data Source={backup};Mode=ReadOnly;Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal(10L,cmd.ExecuteScalar());
        }
        var recovered = Shop.Restore(backup,Path.Combine(root,"recovered"));
        Assert.True(recovered.Me("m").Manager);
        Assert.Equal("prior",recovered.Configuration("o").Identity.Store);
    }

    [Fact]
    public void DesktopExportChecksFollowTheActivePlanAndEmployee()
    {
        var session = new DesktopSession(shop,clock);
        session.Handle("login",JsonSerializer.SerializeToElement(new Login("Owner","test-only-pass"),JsonSerializerOptions.Web));
        session.RequireAction("catalogImport");
        Apply(Plan());
        Assert.Throws<UnauthorizedAccessException>(()=>session.RequireAction("catalogImport"));
        Assert.Throws<UnauthorizedAccessException>(()=>session.RequireAction("reports"));
        Assert.Throws<UnauthorizedAccessException>(()=>session.Excel("2026"));
        Apply(Plan("mobile",2));
        session.RequireAction("reports");
        Assert.NotEmpty(session.Excel("2026"));
    }

    [Fact]
    public void StartupRejectsCorruptRolesAndSignedHistory()
    {
        shop.SaveRole(owner,new("Viewer",["reports"]));
        Apply(Plan());
        using var db = new SqliteConnection($"Data Source={Path.Combine(root,"market.db")};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE employee_role SET permissions='invalid'";
        cmd.ExecuteNonQuery();
        Assert.Contains("DB-ROLE", Assert.Throws<StoreError>(()=>Open(root)).Message);
        cmd.CommandText = "UPDATE employee_role SET permissions='[]';DROP TRIGGER configuration_immutable;UPDATE configuration_history SET document='{}'";
        cmd.ExecuteNonQuery();
        Assert.Throws<StoreError>(()=>Open(root));
        Assert.Throws<StoreError>(()=>shop.Backup(owner));
    }
}
