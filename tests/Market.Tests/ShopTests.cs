using Market.Core;
using Xunit;
using Microsoft.Data.Sqlite;

namespace Market.Tests;

public sealed class ShopTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("narin-test").FullName;
    readonly Shop shop;
    readonly string owner;
    readonly TestClock clock = new();
    class TestClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 31, 23, 59, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    public ShopTests()
    {
        shop = new(dir, clock);
        owner = shop.Initialize(new("Market", "Alan", "testonlypassword", true)).Id;
    }

    public void Dispose() => Directory.Delete(dir, true);
    Product Milk => shop.Catalog(owner)[0];
    static Payment Sale(Product p, int q = 1) => new(Guid.NewGuid(), [new(p.Id!, q, p.Price)], p.Price * q);

    [Fact]
    public void AtomicWhenSecondItemRunsOut()
    {
        var p = Milk;
        var other = shop.Catalog(owner)[1];
        Assert.Throws<StoreError>(() => shop.Pay(owner, new(Guid.NewGuid(),
            [new(p.Id!, 1, p.Price), new(other.Id!, other.Stock + 1, other.Price)], 100000)));
        Assert.Equal(p, Milk);
        Assert.Empty(shop.History(owner));
    }

    [Fact]
    public void CashPriceAndQuantitiesCheckedOnServer()
    {
        var p = Milk;
        var sale = Sale(p);
        Assert.Throws<StoreError>(() => shop.Pay(owner, sale with { Cash = 0 }));
        Assert.Throws<StoreError>(() => shop.Pay(owner, sale with { Items = [new(p.Id!, 1, 1)] }));
        Assert.Throws<StoreError>(() => shop.Pay(owner, Sale(p, -1)));
        Assert.Throws<StoreError>(() => shop.Pay(owner, sale with { Items = [sale.Items[0], sale.Items[0]] }));
        Assert.Equal(p, Milk);
    }

    [Fact]
    public void RetryAndReopen()
    {
        var p = Milk;
        var sale = Sale(p, 2) with { Cash = 5000 };
        var receipt = shop.Pay(owner, sale);
        var reopened = new Shop(dir, clock);
        Assert.Equal(receipt.Number, reopened.Pay(owner, sale).Number);
        Assert.Equal(2000, receipt.Cash - receipt.Total);
        Assert.Throws<StoreError>(() => shop.Pay(owner, sale with { Cash = 6000 }));
        Assert.Equal(p.Stock - 2, Milk.Stock);
        Assert.Single(shop.History(owner));
        Assert.Throws<StoreError>(() => shop.SaveProduct(owner, p));
    }

    [Fact]
    public void RefundUsesOriginalCostAndPriceAcrossMonths()
    {
        var p = Milk;
        var sale = shop.Pay(owner, Sale(p, 3));
        shop.SaveProduct(owner, Milk with { Price = 9999, Cost = 8000 });
        shop.CloseShift(owner, new(shop.Shifts(owner).Single().Id, sale.Total));
        clock.Now = clock.Now.AddMinutes(2);
        var ret = Sale(p, 2) with { Original = sale.Id };
        var result = shop.Pay(owner, ret);
        Assert.Equal(result.Id, shop.Pay(owner, ret).Id);
        Assert.Throws<StoreError>(() => shop.Pay(owner, ret with { Id = Guid.NewGuid() }));
        Assert.Throws<StoreError>(() => shop.Pay(owner, Sale(p) with { Original = result.Id }));
        Assert.Equal(p.Stock - 1, Milk.Stock);
        Assert.Equal(1200, shop.Report(owner, "2026-12").Single().Profit);
        Assert.Equal(-800, shop.Report(owner, "2027-01").Single().Profit);
        Assert.Equal(3000, result.Total);
    }

    [Fact]
    public async Task CannotSellLastItemTwice()
    {
        var p = Milk;
        bool Sell()
        {
            try { shop.Pay(owner, Sale(p, p.Stock)); return true; }
            catch (StoreError) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(Sell), Task.Run(Sell));
        Assert.Equal(1, results.Count(x => x));
        Assert.Equal(0, Milk.Stock);
    }

    [Fact]
    public void CashierPermissionsAndDeactivation()
    {
        var login = new Login("Cashier", "cashierpassword");
        var id = shop.AddCashier(owner, login).Id;
        Assert.Equal(id, shop.SignIn(login).Id);
        Assert.Null(shop.Catalog(id)[0].Cost);
        var sale = shop.Pay(id, Sale(Milk));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Pay(id, Sale(Milk) with { Original = sale.Id }));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Report(id, "2026-12"));
        Assert.Throws<UnauthorizedAccessException>(() => shop.SaveProduct(id, Milk));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Backup(id));
        Assert.Throws<StoreError>(() => shop.Initialize(new("Again", "Two", "somepassword", false)));
        shop.SetActive(owner, id, false);
        Assert.Throws<UnauthorizedAccessException>(() => shop.Catalog(id));
        Assert.Throws<StoreError>(() => shop.SignIn(login));
    }

    [Fact]
    public void CanOpenVerifiedBackupAndKeepLeadingZeros()
    {
        var id = shop.SaveSupplier(owner, new(null, "Local", "0750"));
        var p = Milk;
        shop.SaveProduct(owner, p with { Barcode = "0001", Supplier = id });
        Assert.Throws<SqliteException>(() => shop.SaveProduct(owner, Milk with { Id = null }));
        shop.Pay(owner, Sale(p));
        Assert.Single(Directory.GetFiles(Path.Combine(dir, "backups"), "daily-*.db"));
        var path = shop.Backup(owner);
        var restore = Directory.CreateDirectory(Path.Combine(dir, "recovered")).FullName;
        File.Copy(path, Path.Combine(restore, "market.db"));
        var recovered = new Shop(restore, clock);
        Assert.Equal("0001", recovered.Catalog(owner)[0].Barcode);
        Assert.Equal(Milk, recovered.Catalog(owner)[0]);
        Assert.Single(recovered.History(owner));
    }
}
