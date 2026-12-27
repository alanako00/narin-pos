using Market.Core;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class StabilityTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("narin-stability-").FullName;
    string Target => Path.Combine(root, "restored");
    public void Dispose() => Directory.Delete(root, true);

    static void Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Pooling = false, ForeignKeys = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    static string Migration(string name)
    {
        using var script = new StreamReader(typeof(Shop).Assembly
            .GetManifestResourceStream($"Market.Core.{name}.sql")!);
        return script.ReadToEnd();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void RestoreEachSchemaPreservesOriginalFinancialHistory(int version)
    {
        string input = Path.Combine(root, "source.db");
        string[] upgrades = ["Upgrade", "ExpandLimits", "Operations", "Credit", "ReceiptSettings",
            "Business", "BusinessCustomization", "Tracking", "StoreFeatures"];
        Execute(input, Migration("Schema") + """
            INSERT INTO store VALUES(1,'branch','Example');
            INSERT INTO employee VALUES('u','Owner','unused',1,1);
            INSERT INTO product VALUES('p','001','Tea','Food',350,1000,3,0,NULL,'box',1);
            INSERT INTO receipt VALUES(7,'r','branch','u',NULL,'2025-01-01','2025-01-01',2000,2500,'{}');
            INSERT INTO line VALUES('r','p','Tea','001',2,1000,350);
            INSERT INTO movement VALUES('m','p','u',NULL,'2025-01-01',5,'Opening');
            INSERT INTO movement VALUES('s','p','u','r','2025-01-01',-2,'Sale');
            """ + string.Join("\n", upgrades.Take(version - 1).Select(Migration)));
        var source = File.ReadAllBytes(input);
        var restored = Shop.Restore(input, Target);
        Assert.Equal(source, File.ReadAllBytes(input));
        Assert.Equal(version < 10 ? 1 : 0, Directory.Exists(Path.Combine(Target, "backups"))
            ? Directory.GetFiles(Path.Combine(Target, "backups"), "before-upgrade-*.db").Length : 0);
        Assert.True(restored.Me("u").Owner);
        Assert.Equal(3, Assert.Single(restored.Catalog("u")).Stock);
        Assert.Equal(7, restored.Details("u", "r").Number);
        Assert.Equal(500, restored.Details("u", "r").Change);
        Assert.Equal(1300, Assert.Single(new Shop(Target).Report("u", "2025")).Profit);
        Assert.True(File.Exists(restored.Backup("u")));
    }

    [Theory]
    [InlineData("DELETE FROM store", "DB-STORE")]
    [InlineData("UPDATE employee SET active=0", "DB-OWNER")]
    [InlineData("UPDATE product SET stock=stock+1", "DB-STOCK")]
    [InlineData("UPDATE movement SET product='unknown'", "DB-LINK")]
    [InlineData("PRAGMA user_version=99", "DB-VERSION")]
    public void InvalidBackupIdentifiesTheProblemBeforeWriting(string damage, string code)
    {
        var shop = new Shop(root);
        var user = shop.Initialize(new("Private store", "Owner", "only-for-tests", true)).Id;
        var backup = shop.Backup(user);
        Execute(backup, damage);
        var original = File.ReadAllBytes(backup);
        var error = Assert.Throws<StoreError>(() => Shop.Restore(backup, Target));
        Assert.Contains(code, error.Message);
        Assert.DoesNotContain("Private store", error.Message);
        Assert.False(Directory.Exists(Target));
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.Equal("Private store", shop.StoreName());
    }

    [Fact]
    public void UnconfiguredLegacyFileIsNotAnInitializedBackup()
    {
        var input = Path.Combine(root, "empty.db");
        Execute(input, Migration("Schema"));
        var error = Assert.Throws<StoreError>(() => Shop.Restore(input, Target));
        Assert.Contains("DB-EMPTY", error.Message);
        Assert.False(Directory.Exists(Target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefundMustMatchItsOriginalSaleEvenWhenCustomerBalancesArePositive(bool excessCredit)
    {
        var shop = new Shop(root);
        var user = shop.Initialize(new("Test", "Owner", "only-for-tests", false)).Id;
        var customer = shop.SaveCustomer(user, new(null, "Buyer", "", 0));
        var product = shop.SaveProduct(user, new(null, "001", "Tea", "Test", 400, 1000, 3, 0, null));
        Item[] items = [new(product, 1, 1000)];
        var sale = shop.Pay(user, new(Guid.NewGuid(), items, 800, Customer: customer, Credit: 200));
        shop.Pay(user, new(Guid.NewGuid(), items, 0, Customer: customer, Credit: 1000));
        shop.Pay(user, new(Guid.NewGuid(), items, 0, Original: sale.Id));
        var backup = shop.Backup(user);
        // Both the customer and receipt totals still reconcile in isolation.
        Execute(backup, excessCredit ? """
            UPDATE receipt SET credit=500 WHERE original IS NOT NULL;
            UPDATE customer_ledger SET amount=-500 WHERE amount=-200;
            """ : """
            INSERT INTO customer(id,name,phone) VALUES('other','Other','');
            UPDATE receipt SET customer='other' WHERE credit=1000 OR original IS NOT NULL;
            UPDATE customer_ledger SET customer='other' WHERE amount IN (1000,-200);
            """);
        var error = Assert.Throws<StoreError>(() => Shop.Restore(backup, Target));
        Assert.Contains("DB-REFUND", error.Message);
        Assert.False(Directory.Exists(Target));
        Assert.Equal(1000, Assert.Single(shop.Customers(user)).Balance);
    }

    [Theory]
    [InlineData("DELETE FROM store", "DB-STORE")]
    [InlineData("UPDATE employee SET active=0", "DB-OWNER")]
    public void StartupRejectsDamagedIdentityInsteadOfOfferingSetup(string damage, string code)
    {
        var shop = new Shop(root);
        var owner = shop.Initialize(new("Example", "Owner", "only-for-tests", true)).Id;
        var backup = shop.Backup(owner);
        Execute(Path.Combine(root, "market.db"), damage);
        Assert.Contains(code, Assert.Throws<StoreError>(() => new Shop(root)).Message);
        Assert.True(Shop.Restore(backup, Target).Me(owner).Owner);
    }

    [Fact]
    public void FailedDailyVerificationLeavesNoSaleOrPartialBackup()
    {
        var shop = new Shop(root);
        var owner = shop.Initialize(new("Example", "Owner", "only-for-tests", true)).Id;
        var saved = shop.Backup(owner);
        var item = shop.Catalog(owner).First();
        Execute(Path.Combine(root, "market.db"), "UPDATE product SET stock=stock+1");
        var request = new Payment(Guid.NewGuid(), [new(item.Id!, 1, item.Price)], item.Price);
        Assert.Contains("DB-STOCK", Assert.Throws<StoreError>(() => shop.Pay(owner, request)).Message);
        Assert.Empty(shop.History(owner));
        Assert.Empty(shop.Shifts(owner));
        Assert.Equal(saved, Assert.Single(Directory.GetFiles(Path.Combine(root, "backups"))));
        Assert.Equal(item, Shop.Restore(saved, Target).Catalog(owner).First());
    }

    [Fact]
    public void MixedTenderPartialReturnsAndRepaymentsReconcileAcrossRestore()
    {
        var shop = new Shop(root);
        var user = shop.Initialize(new("Test", "Owner", "only-for-tests", false)).Id;
        var customer = shop.SaveCustomer(user, new(null, "Buyer", "", 0));
        var tea = shop.SaveProduct(user, new(null, "001", "Tea", "Food", 400, 1000, 10, 0, null));
        var rice = shop.SaveProduct(user, new(null, "002", "Rice", "Food", 1000, 2000, 2000, 0, null, Weighted: true));
        shop.SavePromotion(user, new(tea, 10, "2000-01-01", "2099-12-31"));
        var shift = shop.StartShift(user, 500);
        Item[] items = [new(tea, 2, 1000), new(rice, 500, 2000)];
        var pay = new Payment(Guid.NewGuid(), items, 1000, Discount: 20, Card: 750,
            Customer: customer, Credit: 750, Percent: 10, ApplyOffers: true, ExpectedTotal: 2500);
        Assert.Equal(new SaleQuote(3000, 200, 300, 2500), shop.Quote(user, items, 20, 10, true));
        var sale = shop.Pay(user, pay);
        Assert.Equal(500, sale.Discount);
        Assert.Equal(new long[] {1607, 893}, sale.Items!.Select(i => i.Net));
        var repayment = Guid.NewGuid();
        shop.RepayCustomer(user, customer, repayment, 200, 100);
        shop.Spend(user, new(Guid.NewGuid(), "Till", 150, true));
        shop.Spend(user, new(Guid.NewGuid(), "Other", 50, false));
        Assert.Equal(1550, Assert.Single(shop.Shifts(user)).Expected);
        Assert.Equal(1000, shop.Dashboard(user).Today.AfterExpenses);
        var first = shop.Pay(user, new(Guid.NewGuid(), [new(tea, 1, 1000)], 0, Original: sale.Id));
        Assert.Equal((803L, 321L, 241L, 241L), (first.Total, first.Cash, first.Card, first.Credit));

        var restored = Shop.Restore(shop.Backup(user), Target);
        Assert.Equal(sale.Id, restored.Pay(user, pay).Id);
        restored.RepayCustomer(user, customer, repayment, 200, 100);
        Assert.Throws<StoreError>(() => restored.RepayCustomer(user, customer, repayment, 100, 200));
        Assert.Equal(209, Assert.Single(restored.Customers(user)).Balance);
        var last = restored.Pay(user, new(Guid.NewGuid(), [new(tea, 1, 1000), items[1]], 0, Original: sale.Id));
        Assert.Equal((1697L, 979L, 509L, 209L), (last.Total, last.Cash, last.Card, last.Credit));
        Assert.Equal(0, Assert.Single(restored.Customers(user)).Balance);
        Assert.Equal(new[] {10, 2000}, restored.Catalog(user).Select(p => p.Stock));
        Assert.Equal(0, restored.CloseShift(user, new(shift, 250)).Difference);
        var summary = restored.Dashboard(user).Today;
        Assert.Equal((0L, 0L, -200L), (summary.Net, summary.Profit, summary.AfterExpenses));
        Assert.Equal(3, restored.History(user).Count);
        Assert.True(File.Exists(restored.Backup(user)));
    }
}
